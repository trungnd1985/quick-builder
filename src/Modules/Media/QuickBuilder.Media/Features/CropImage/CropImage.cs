using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using QuickBuilder.Media.Contracts;
using QuickBuilder.Media.Domain;
using QuickBuilder.Media.Features.ImagePresets;
using QuickBuilder.Media.Features.UploadFile;
using QuickBuilder.Media.Imaging;
using QuickBuilder.Media.Infrastructure;
using QuickBuilder.Media.Variants;
using QuickBuilder.Shared.Infrastructure.Dispatch;
using QuickBuilder.Shared.Infrastructure.MultiSite;
using QuickBuilder.Shared.Infrastructure.Storage;
using QuickBuilder.Shared.Kernel.Authorization;
using QuickBuilder.Shared.Kernel.Dispatch;
using QuickBuilder.Shared.Kernel.Results;
using QuickBuilder.Sites.Contracts;

namespace QuickBuilder.Media.Features.CropImage;

/// <summary>A crop request's area (contracts/media-api.yaml <c>CropArea</c>).</summary>
public sealed record CropAreaRequest(int X, int Y, int Width, int Height);

/// <summary>Exactly one of a preset, a size, or a free crop (<c>CropTarget</c>).</summary>
public sealed record CropTargetRequest(string? Preset, int? Width, int? Height, bool? Free);

/// <summary>The body of <c>POST …/files/{fileId}/crops</c> (contracts/media-api.yaml <c>CropRequest</c>).</summary>
public sealed record CropRequest(
    Guid? AttemptId,
    int? ExpectedContentVersion,
    CropAreaRequest? Area,
    CropTargetRequest? Target,
    bool Enlarge = false,
    string? Format = null,
    string? FileName = null,
    string? AltText = null);

internal sealed record CropImageCommand(Guid SiteId, Guid FileId, Guid UserId, CropRequest Body, string PathBase)
    : ICommand<CropOutcome>;

/// <summary>A new or already-made crop, or why there is none.</summary>
internal sealed record CropOutcome(
    MediaFileDto? File,
    bool Created,
    bool Enlarged,
    (int Width, int Height)? ReducedFrom,
    bool PlacedAtTopLevel,
    Error? Error,
    IReadOnlyDictionary<string, object?>? Extensions = null)
{
    public static CropOutcome Refused(Error error, IReadOnlyDictionary<string, object?>? extensions = null) =>
        new(null, false, false, null, false, error, extensions);

    public static CropOutcome Invalid(string field, string detail) =>
        Refused(MediaErrors.InvalidCrop(detail), new Dictionary<string, object?> { ["field"] = field });
}

/// <summary>
/// Makes a new library file from an area of an image, at a chosen size (070 US1–US3; FR-001,
/// FR-006 to FR-016; research IP-01 to IP-08). The original is never changed.
/// </summary>
/// <remarks>
/// In order (data-model.md §4):
/// <list type="number">
/// <item>An attempt already saved answers with its file, doing nothing (IP-07).</item>
/// <item>The original must exist, out of the trash, be croppable and be at the version the
/// member saw.</item>
/// <item>The target is resolved against the site's list at this moment; a hidden or unknown
/// preset is refused.</item>
/// <item><see cref="CropPlan.Resolve"/> checks the area and decides the size.</item>
/// <item>The crop takes an <see cref="ImagingSlots"/> slot within <c>Media:Variants:Timeout</c>,
/// waiting included: running out while waiting is <c>media.busy</c>, while encoding
/// <c>media.crop_failed</c> (IP-08).</item>
/// <item>The bytes go through <see cref="UploadPipeline"/> and <see cref="LibraryWriter"/> exactly as
/// an upload's do, with the derivation saved in the same transaction (IP-05).</item>
/// </list>
/// </remarks>
internal sealed class CropImageHandler(
    MediaDbContext database,
    ISiteDirectory sites,
    IFileStorage storage,
    ImagePresetStore presets,
    MediaFileMapper mapper,
    UploadPipeline pipeline,
    LibraryWriter writer,
    ImagingSlots slots,
    ICropEncoder encoder,
    ImagingRuntime imaging,
    IOptions<MediaOptions> options,
    TimeProvider clock,
    ILogger<CropImageHandler> logger) : ICommandHandler<CropImageCommand, CropOutcome>
{
    private const string AttemptIndex = "ix_file_derivations_site_attempt";
    private const string Reason = "Admin crop on a site named explicitly in the route (001 FR-011b).";

    public async Task<CropOutcome> HandleAsync(CropImageCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var body = command.Body;

        if (await sites.FindByIdAsync(command.SiteId, cancellationToken).ConfigureAwait(false) is null)
        {
            return CropOutcome.Refused(MediaErrors.SiteNotFound);
        }

        if (body.AttemptId is not { } attemptId || attemptId == Guid.Empty)
        {
            return CropOutcome.Invalid("attemptId", "An attempt id is required.");
        }

        if (body.ExpectedContentVersion is not { } expectedVersion)
        {
            return CropOutcome.Invalid("expectedContentVersion", "The content version the member saw is required.");
        }

        if (body.Area is not { } areaBody)
        {
            return CropOutcome.Invalid("area", "An area is required.");
        }

        if (await AlreadyMadeAsync(command, attemptId, cancellationToken).ConfigureAwait(false) is { } earlier)
        {
            return earlier;
        }

        var source = await database.MediaFiles
            .AcrossAllSites(Reason)
            .AsNoTracking()
            .FirstOrDefaultAsync(f => f.Id == command.FileId && f.SiteId == command.SiteId, cancellationToken)
            .ConfigureAwait(false);

        if (source is null)
        {
            return CropOutcome.Refused(MediaErrors.NotFound);
        }

        if (!mapper.IsCroppable(source) || source.Width is not { } imageWidth || source.Height is not { } imageHeight)
        {
            return CropOutcome.Refused(MediaErrors.CropUnsupported);
        }

        if (source.ContentVersion != expectedVersion)
        {
            return CropOutcome.Refused(MediaErrors.Conflict);
        }

        var target = await ResolveTargetAsync(command.SiteId, body, cancellationToken).ConfigureAwait(false);
        if (target.Outcome is { } refusedTarget)
        {
            return refusedTarget;
        }

        var format = target.DefaultFormat;
        if (body.Format is not null && !OutputFormats.TryParse(body.Format, out format))
        {
            return CropOutcome.Invalid("format", "The format must be original, jpeg, png or webp.");
        }

        var outputType = OutputFormats.TypeFor(format, source.Type);
        if (outputType.Mime == "image/avif" && !imaging.AvifVariants)
        {
            return CropOutcome.Refused(MediaErrors.CropUnsupported);
        }

        var area = new CropArea(areaBody.X, areaBody.Y, areaBody.Width, areaBody.Height);
        var enlarge = body.Enlarge && target.Target is CropTarget.Fixed;
        var decision = CropPlan.Resolve(imageWidth, imageHeight, area, target.Target!, enlarge, options.Value.MaxImagePixels);
        if (!decision.IsValid)
        {
            return CropOutcome.Invalid(decision.Field!, decision.Detail!);
        }

        var size = decision.Size!;
        var encoded = await EncodeAsync(source, new CropJob(source.Type, area, size.Width, size.Height, outputType), cancellationToken)
            .ConfigureAwait(false);
        if (encoded.Error is { } encodeError)
        {
            return CropOutcome.Refused(encodeError);
        }

        // The folder is the original's at save time; it may have been moved meanwhile, or put in
        // the trash, which counts as gone.
        var placement = await database.MediaFiles
            .AcrossAllSites(Reason)
            .AsNoTracking()
            .Where(f => f.Id == source.Id && f.SiteId == command.SiteId)
            .Select(f => new { f.FolderId })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (placement is null)
        {
            return CropOutcome.Refused(MediaErrors.NotFound);
        }

        var fileId = Guid.NewGuid();
        var key = MediaStorageKeys.For(command.SiteId, fileId);
        var name = FileName(body.FileName, source, target, size, format, outputType);

        await using var content = new MemoryStream(encoded.Bytes!, writable: false);
        var stored = await pipeline.StoreAsync(key, Uri.EscapeDataString(name), outputType.Mime, content, cancellationToken)
            .ConfigureAwait(false);
        if (stored.IsFailure)
        {
            return CropOutcome.Refused(stored.Error);
        }

        var (targetWidth, targetHeight) = target.Target is CropTarget.Fixed fixedTarget
            ? ((int?)fixedTarget.Width, (int?)fixedTarget.Height)
            : (null, null);
        var derivation = FileDerivation.For(
            fileId,
            command.SiteId,
            attemptId,
            source.Id,
            source.ContentVersion,
            imageWidth,
            imageHeight,
            target.PresetKey,
            target.PresetId,
            target.PresetName,
            area,
            targetWidth,
            targetHeight,
            size.Enlarged,
            format,
            clock.GetUtcNow());

        Result<LibraryAddition> added;
        try
        {
            added = await writer.AddAsync(
                new LibraryEntry(
                    stored.Value,
                    fileId,
                    command.SiteId,
                    command.UserId,
                    placement.FolderId,
                    command.PathBase,
                    AltText: body.AltText ?? source.AltText ?? string.Empty,
                    FallBackToTopLevel: true),
                cancellationToken,
                sameSave: _ => database.FileDerivations.Add(derivation)).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: AttemptIndex })
        {
            // A concurrent retry of the same attempt saved first; its bytes are the answer, and
            // the writer has already removed ours.
            return await AlreadyMadeAsync(command, attemptId, cancellationToken).ConfigureAwait(false)
                ?? CropOutcome.Refused(MediaErrors.Conflict);
        }

        if (added.IsFailure)
        {
            return CropOutcome.Refused(added.Error);
        }

        // Identifiers and the preset key only: names can be personal data (003 FR-030).
        logger.LogInformation(
            "Media file {MediaFileId} cropped from {SourceFileId} on site {SiteId} ({Width} × {Height}, preset {PresetKey}).",
            fileId, source.Id, command.SiteId, size.Width, size.Height, target.PresetKey ?? (target.PresetId is null ? "none" : "custom"));

        return new CropOutcome(added.Value.Dto, Created: true, size.Enlarged, size.ReducedFrom, added.Value.PlacedAtTopLevel, Error: null);
    }

    /// <summary>The file an earlier request of the same attempt made, as it is now; null when there is none.</summary>
    private async Task<CropOutcome?> AlreadyMadeAsync(CropImageCommand command, Guid attemptId, CancellationToken cancellationToken)
    {
        var earlier = await database.FileDerivations
            .AcrossAllSites(Reason)
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.SiteId == command.SiteId && d.AttemptId == attemptId, cancellationToken)
            .ConfigureAwait(false);
        if (earlier is null)
        {
            return null;
        }

        var file = await database.MediaFiles
            .AcrossAllSites(Reason)
            .AsNoTracking()
            .FirstOrDefaultAsync(f => f.Id == earlier.FileId && f.SiteId == command.SiteId, cancellationToken)
            .ConfigureAwait(false);
        if (file is null)
        {
            return CropOutcome.Refused(MediaErrors.NotFound);
        }

        var dto = (await mapper.MapAsync([file], command.SiteId, command.PathBase, checkAvailability: false, cancellationToken).ConfigureAwait(false))[0];
        (int, int)? reducedFrom = earlier.TargetWidth is { } w && earlier.TargetHeight is { } h && (file.Width < w || file.Height < h)
            ? (w, h)
            : null;
        return new CropOutcome(dto, Created: false, earlier.Enlarged, reducedFrom, PlacedAtTopLevel: false, Error: null);
    }

    private sealed record ResolvedTarget(
        CropTarget? Target,
        OutputFormat DefaultFormat,
        string? PresetKey,
        Guid? PresetId,
        string? PresetName,
        string Slug,
        CropOutcome? Outcome);

    private async Task<ResolvedTarget> ResolveTargetAsync(Guid siteId, CropRequest body, CancellationToken cancellationToken)
    {
        static ResolvedTarget Refuse(CropOutcome outcome) => new(null, OutputFormat.Original, null, null, null, string.Empty, outcome);

        var t = body.Target;
        var given = t is null ? 0 : (t.Preset is null ? 0 : 1) + (t.Width is null && t.Height is null ? 0 : 1) + (t.Free == true ? 1 : 0);
        if (given != 1)
        {
            return Refuse(CropOutcome.Invalid("target", "Give exactly one of a preset, a width and height, or a free crop."));
        }

        if (t!.Free == true)
        {
            return new(CropTarget.Free, OutputFormat.Original, null, null, null, "crop", null);
        }

        if (t.Preset is { } keyOrId)
        {
            var (list, _, _) = await presets.LoadAsync(siteId, track: false, cancellationToken).ConfigureAwait(false);
            if (list.Find(keyOrId) is not { } preset)
            {
                return Refuse(CropOutcome.Refused(MediaErrors.PresetNotFound));
            }

            var slug = preset.Key ?? Slug(preset.Name) ?? "crop";
            return new(new CropTarget.Fixed(preset.Width, preset.Height), preset.Format, preset.Key, preset.Id, preset.Name, slug, null);
        }

        if (t.Width is not { } width || t.Height is not { } height)
        {
            return Refuse(CropOutcome.Invalid("target", "A size needs both a width and a height."));
        }

        return new(new CropTarget.Fixed(width, height), OutputFormat.Original, null, null, null, "crop", null);
    }

    private async Task<(byte[]? Bytes, Error? Error)> EncodeAsync(MediaFile source, CropJob job, CancellationToken cancellationToken)
    {
        var limit = options.Value.Variants.Timeout;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(limit);

        try
        {
            await slots.WaitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(
                "A crop of media file {MediaFileId} on site {SiteId} waited longer than {Timeout} for an imaging slot.",
                source.Id, source.SiteId, limit);
            return (null, MediaErrors.Busy);
        }

        // The slot is held until the encoder has really stopped, even when this request stops
        // waiting for it at the timeout: that is what keeps CPU use bounded (FR-016).
        Task encoding = Task.CompletedTask;
        try
        {
            var original = await storage.OpenReadAsync(new StorageKey(source.StorageKey), timeout.Token).ConfigureAwait(false);
            if (original is null)
            {
                logger.LogWarning("Media file {MediaFileId} on site {SiteId} has no stored bytes; it cannot be cropped.", source.Id, source.SiteId);
                return (null, MediaErrors.CropUnsupported);
            }

            var encode = EncodeAndCloseAsync(original, job, timeout.Token);
            encoding = encode;
            return (await encode.WaitAsync(timeout.Token).ConfigureAwait(false), null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(
                "A crop of media file {MediaFileId} on site {SiteId} took longer than {Timeout}; nothing was saved.",
                source.Id, source.SiteId, limit);
            return (null, MediaErrors.CropFailed);
        }
        catch (CropEncodingException ex)
        {
            logger.LogWarning(ex, "Media file {MediaFileId} on site {SiteId} could not be cropped.", source.Id, source.SiteId);
            return (null, MediaErrors.CropFailed);
        }
        finally
        {
            slots.ReleaseAfter(encoding);
        }
    }

    private async Task<byte[]> EncodeAndCloseAsync(StoredFile original, CropJob job, CancellationToken cancellationToken)
    {
        await using (original.ConfigureAwait(false))
        {
            return await encoder.EncodeAsync(original.Content, job, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The new file's display name: the member's, or <c>&lt;original&gt;-&lt;preset&gt;-&lt;w&gt;x&lt;h&gt;</c>
    /// (FR-011). Either way its extension is the output format's (IP-06).
    /// </summary>
    private static string FileName(string? requested, MediaFile source, ResolvedTarget target, CropSize size, OutputFormat format, MediaFileType outputType)
    {
        var extension = format == OutputFormat.Original ? source.Extension : outputType.Extensions[0];
        var stem = Stem(requested);
        if (string.IsNullOrWhiteSpace(stem))
        {
            stem = $"{Stem(source.FileName)}-{target.Slug}-{size.Width}x{size.Height}";
        }

        return $"{stem}.{extension}";
    }

    private static string Stem(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        var trimmed = name.Trim();
        var dot = trimmed.LastIndexOf('.');
        return dot > 0 ? trimmed[..dot] : trimmed;
    }

    /// <summary>Lower-case letters and digits joined by hyphens; null when nothing is left.</summary>
    private static string? Slug(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var builder = new StringBuilder(name.Length);
        foreach (var c in Shared.Kernel.Text.SearchText.Normalise(name))
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                builder.Append(c);
            }
            else if (builder.Length > 0 && builder[^1] != '-')
            {
                builder.Append('-');
            }
        }

        var slug = builder.ToString().Trim('-');
        return slug.Length == 0 ? null : slug;
    }
}

/// <summary>Administrative surface: crop an image into a new file (070 contracts/media-api.yaml <c>cropMediaFile</c>).</summary>
[ApiController]
[Route("api/v1/media/sites/{siteId:guid}/files/{fileId:guid}/crops")]
public sealed class CropImageController(IDispatcher dispatcher, IAccessEvaluator access, IOptions<JsonOptions> json) : ControllerBase
{
    /// <summary>Creates a new image from an area of this one. Retrying the same attempt answers with the same file.</summary>
    [HttpPost]
    [RequireCapability(MediaCapabilities.Upload)]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> PostAsync(Guid siteId, Guid fileId, [FromBody] CropRequest body, CancellationToken cancellationToken)
    {
        var command = new CropImageCommand(
            siteId,
            fileId,
            access.UserId ?? throw new InvalidOperationException("Crop reached without a signed-in user."),
            body,
            Request.PathBase.Value ?? string.Empty);

        var outcome = await dispatcher.SendAsync(command, cancellationToken).ConfigureAwait(false);

        if (outcome.Error is { } error)
        {
            if (error.Code == MediaErrors.Busy.Code)
            {
                Response.Headers.RetryAfter = "2";
            }

            return MediaErrorResults.ToActionResult(error, outcome.Extensions);
        }

        // CropResult is MediaFile plus three fields (contracts/media-api.yaml).
        var result = JsonSerializer.SerializeToNode(outcome.File, json.Value.JsonSerializerOptions)!.AsObject();
        result["enlarged"] = outcome.Enlarged;
        result["reducedFrom"] = outcome.ReducedFrom is { } reduced
            ? new JsonObject { ["width"] = reduced.Width, ["height"] = reduced.Height }
            : null;
        result["placedAtTopLevel"] = outcome.PlacedAtTopLevel;

        return outcome.Created
            ? Created($"{Request.PathBase}/api/v1/media/sites/{siteId}/files/{outcome.File!.Id}/content", result)
            : Ok(result);
    }
}
