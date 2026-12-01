using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using QuickBuilder.Media.Domain;
using QuickBuilder.Media.Infrastructure;
using QuickBuilder.Shared.Infrastructure.Dispatch;
using QuickBuilder.Shared.Infrastructure.MultiSite;
using QuickBuilder.Shared.Kernel.Authorization;
using QuickBuilder.Shared.Kernel.Dispatch;
using QuickBuilder.Shared.Kernel.Results;
using QuickBuilder.Sites.Contracts;

namespace QuickBuilder.Media.Features.ImagePresets;

/// <summary>One preset as the API shows it (070 contracts/media-api.yaml <c>ImagePreset</c>).</summary>
/// <param name="Kind"><c>builtin</c> or <c>custom</c>.</param>
/// <param name="Name">A custom preset's name; null for built-ins, which the admin names in its language.</param>
public sealed record ImagePresetResponse(string Kind, string? Key, Guid? Id, string? Name, int Width, int Height, string Format, bool Hidden);

/// <summary>A site's preset list (contracts/media-api.yaml <c>ImagePresetList</c>).</summary>
/// <param name="Revision">0 while the site has never saved its list.</param>
public sealed record ImagePresetListResponse(long Revision, bool CanManage, IReadOnlyList<ImagePresetResponse> Presets);

internal sealed record GetImagePresetsQuery(Guid SiteId) : IQuery<Result<ImagePresetListResponse>>;

/// <summary>The body of <c>PUT …/image-presets</c> (contracts/media-api.yaml <c>SaveImagePresets</c>).</summary>
public sealed record SaveImagePresetsRequest(long? ExpectedRevision, IReadOnlyList<SavedPresetRequest>? Presets);

/// <summary>One entry of a save: a built-in by key with whether it is hidden, or a custom preset in full.</summary>
public sealed record SavedPresetRequest(string? Kind, string? Key, bool Hidden, Guid? Id, string? Name, int Width, int Height, string? Format);

internal sealed record SaveImagePresetsCommand(Guid SiteId, Guid UserId, SaveImagePresetsRequest Body) : ICommand<PresetSaveOutcome>;

/// <summary>The saved list, or why it was refused, with the problem's extra members.</summary>
internal sealed record PresetSaveOutcome(ImagePresetListResponse? List, Error? Error, IReadOnlyDictionary<string, object?>? Extensions = null)
{
    public static PresetSaveOutcome Refused(Error error, IReadOnlyDictionary<string, object?>? extensions = null) => new(null, error, extensions);
}

/// <summary>Reads a site's preset list, as stored (070 data-model.md §2).</summary>
internal sealed class ImagePresetStore(MediaDbContext database)
{
    /// <summary>The site's list and its revision: the defaults and 0 when it has no row.</summary>
    public async Task<(ImagePresetList List, long Revision, ImagePresetListRow? Row)> LoadAsync(Guid siteId, bool track, CancellationToken cancellationToken)
    {
        var rows = database.ImagePresetLists.AcrossAllSites("Admin read of the presets of a site named explicitly in the route (001 FR-011b).");
        var row = await (track ? rows : rows.AsNoTracking())
            .FirstOrDefaultAsync(l => l.SiteId == siteId, cancellationToken)
            .ConfigureAwait(false);

        return row is null
            ? (ImagePresetList.Defaults, 0, null)
            : (ImagePresetList.FromJson(row.Entries), row.Revision, row);
    }

    public static IReadOnlyList<ImagePresetResponse> ToDto(ImagePresetList list)
    {
        ArgumentNullException.ThrowIfNull(list);
        return
        [
            .. list.Resolve().Select(p => new ImagePresetResponse(
                p.IsBuiltIn ? "builtin" : "custom",
                p.Key,
                p.Id,
                p.Name,
                p.Width,
                p.Height,
                OutputFormats.Name(p.Format),
                p.Hidden)),
        ];
    }
}

/// <summary>A site's presets, hidden built-ins included (FR-023).</summary>
internal sealed class GetImagePresetsHandler(
    ISiteDirectory sites,
    ImagePresetStore store,
    IAccessEvaluator access) : IQueryHandler<GetImagePresetsQuery, Result<ImagePresetListResponse>>
{
    public async Task<Result<ImagePresetListResponse>> HandleAsync(GetImagePresetsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (await sites.FindByIdAsync(query.SiteId, cancellationToken).ConfigureAwait(false) is null)
        {
            return Result.Failure<ImagePresetListResponse>(MediaErrors.SiteNotFound);
        }

        var (list, revision, _) = await store.LoadAsync(query.SiteId, track: false, cancellationToken).ConfigureAwait(false);
        var canManage = await access.HasCapabilityAsync(MediaCapabilities.PresetsManage, query.SiteId, cancellationToken).ConfigureAwait(false);
        return Result.Success(new ImagePresetListResponse(revision, canManage, ImagePresetStore.ToDto(list)));
    }
}

/// <summary>
/// Replaces a site's preset list as one unit (070 US4; FR-020 to FR-022; data-model.md §2).
/// </summary>
/// <remarks>
/// The body is the whole list in its new order. It is validated by <see cref="ImagePresetList.Validate"/>,
/// then saved only if <c>expectedRevision</c> is the stored revision (0 before the first save);
/// otherwise the save is a conflict carrying the list as it is now. Two first saves at once meet
/// at the primary key, and the second is a conflict too. Files cropped with a preset never change.
/// </remarks>
internal sealed class SaveImagePresetsHandler(
    MediaDbContext database,
    ISiteDirectory sites,
    ImagePresetStore store,
    IOptions<MediaOptions> options,
    TimeProvider clock,
    ILogger<SaveImagePresetsHandler> logger) : ICommandHandler<SaveImagePresetsCommand, PresetSaveOutcome>
{
    public async Task<PresetSaveOutcome> HandleAsync(SaveImagePresetsCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (await sites.FindByIdAsync(command.SiteId, cancellationToken).ConfigureAwait(false) is null)
        {
            return PresetSaveOutcome.Refused(MediaErrors.SiteNotFound);
        }

        if (command.Body.ExpectedRevision is not { } expected || command.Body.Presets is not { } presets)
        {
            return Invalid([new PresetProblem(-1, "body", "required")]);
        }

        var entries = new List<PresetEntry>(presets.Count);
        var shapeProblems = new List<PresetProblem>();
        for (var i = 0; i < presets.Count; i++)
        {
            var dto = presets[i];
            if (dto.Kind == "builtin")
            {
                entries.Add(new PresetEntry.BuiltIn(dto.Key ?? string.Empty, dto.Hidden));
            }
            else if (dto.Kind == "custom")
            {
                if (!OutputFormats.TryParse(dto.Format, out var format))
                {
                    shapeProblems.Add(new PresetProblem(i, "format", "unknown"));
                }

                entries.Add(new PresetEntry.Custom(dto.Id, dto.Name ?? string.Empty, dto.Width, dto.Height, format));
            }
            else
            {
                shapeProblems.Add(new PresetProblem(i, "kind", "unknown"));
            }
        }

        if (shapeProblems.Count > 0)
        {
            return Invalid(shapeProblems);
        }

        var validation = ImagePresetList.Validate(entries, options.Value.MaxImagePixels);
        if (!validation.IsValid)
        {
            if (validation.Error!.Code == MediaErrors.PresetNameTaken.Code)
            {
                return PresetSaveOutcome.Refused(
                    validation.Error,
                    new Dictionary<string, object?> { ["index"] = validation.Index, ["withIndex"] = validation.WithIndex });
            }

            return validation.Error.Code == MediaErrors.InvalidPresets.Code
                ? Invalid(validation.Problems)
                : PresetSaveOutcome.Refused(validation.Error);
        }

        var (_, revision, row) = await store.LoadAsync(command.SiteId, track: true, cancellationToken).ConfigureAwait(false);
        if (revision != expected)
        {
            return await ConflictAsync(command.SiteId, cancellationToken).ConfigureAwait(false);
        }

        var now = clock.GetUtcNow();
        if (row is null)
        {
            row = ImagePresetListRow.Create(command.SiteId, validation.List!, now, command.UserId);
            database.ImagePresetLists.Add(row);
        }
        else
        {
            row.Replace(validation.List!, now, command.UserId);
        }

        try
        {
            await database.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            database.ChangeTracker.Clear();
            return await ConflictAsync(command.SiteId, cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            database.ChangeTracker.Clear();
            return await ConflictAsync(command.SiteId, cancellationToken).ConfigureAwait(false);
        }

        logger.LogInformation(
            "Image presets of site {SiteId} saved at revision {Revision} ({Count} of its own).",
            command.SiteId, row.Revision, validation.List!.Entries.Count(e => e is PresetEntry.Custom));

        return new PresetSaveOutcome(new ImagePresetListResponse(row.Revision, CanManage: true, ImagePresetStore.ToDto(validation.List!)), null);
    }

    private static PresetSaveOutcome Invalid(IReadOnlyList<PresetProblem> problems) => PresetSaveOutcome.Refused(
        MediaErrors.InvalidPresets,
        new Dictionary<string, object?> { ["problems"] = problems.Select(p => new { index = p.Index, field = p.Field, code = p.Code }).ToList() });

    private async Task<PresetSaveOutcome> ConflictAsync(Guid siteId, CancellationToken cancellationToken)
    {
        var (list, revision, _) = await store.LoadAsync(siteId, track: false, cancellationToken).ConfigureAwait(false);
        return PresetSaveOutcome.Refused(
            MediaErrors.Conflict,
            new Dictionary<string, object?> { ["current"] = new ImagePresetListResponse(revision, CanManage: true, ImagePresetStore.ToDto(list)) });
    }
}

/// <summary>Administrative surface: a site's image presets (070 contracts/media-api.yaml).</summary>
[ApiController]
[Route("api/v1/media/sites/{siteId:guid}/image-presets")]
public sealed class ImagePresetsController(IDispatcher dispatcher, IAccessEvaluator access) : ControllerBase
{
    /// <summary>The site's preset list, in display order, hidden built-ins included.</summary>
    [HttpGet]
    [RequireCapability(MediaCapabilities.View)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetAsync(Guid siteId, CancellationToken cancellationToken)
    {
        var result = await dispatcher.QueryAsync(new GetImagePresetsQuery(siteId), cancellationToken).ConfigureAwait(false);
        return result.IsFailure ? MediaErrorResults.ToActionResult(result.Error) : Ok(result.Value);
    }

    /// <summary>Replaces the site's preset list; a stale revision is a conflict carrying the current list.</summary>
    [HttpPut]
    [RequireCapability(MediaCapabilities.PresetsManage)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> PutAsync(Guid siteId, [FromBody] SaveImagePresetsRequest body, CancellationToken cancellationToken)
    {
        var command = new SaveImagePresetsCommand(
            siteId,
            access.UserId ?? throw new InvalidOperationException("Preset save reached without a signed-in user."),
            body);

        var outcome = await dispatcher.SendAsync(command, cancellationToken).ConfigureAwait(false);
        return outcome.Error is { } error
            ? MediaErrorResults.ToActionResult(error, outcome.Extensions)
            : Ok(outcome.List);
    }
}
