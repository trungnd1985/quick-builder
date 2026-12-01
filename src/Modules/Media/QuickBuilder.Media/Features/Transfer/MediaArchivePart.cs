using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using QuickBuilder.Media.Domain;
using QuickBuilder.Media.Infrastructure;
using QuickBuilder.Shared.Infrastructure.Data;
using QuickBuilder.Shared.Infrastructure.Storage;
using QuickBuilder.Sites.Contracts.Transfer;

namespace QuickBuilder.Media.Features.Transfer;

/// <summary>
/// The Media module's share of an archive: folders, file records and the bytes of each original
/// (020 contracts/archive-parts.md §3; FR-001, FR-009).
/// </summary>
/// <remarks>
/// Variants are not carried; they are rebuilt (research ST-03). A file's bytes are read by its
/// content-version key, which is never rewritten, so they belong to the snapshot's row. A key
/// that is gone is recorded as missing and does not stop the export (FR-009).
/// </remarks>
internal sealed partial class MediaArchivePart(MediaDbContext database, IFileStorage storage, Microsoft.Extensions.Options.IOptions<MediaOptions> options) : ISiteArchivePart
{
    public const string PartName = "media";

    /// <summary>The site's preset list (070 contracts/site-archive-media.md); absent when it never saved one.</summary>
    public const string PresetsEntry = "image-presets";

    public string Name => PartName;

    public int Order => 20;

    public int Version => 1;

    public IReadOnlyDictionary<string, int> Contracts { get; } = new Dictionary<string, int>();

    public async Task ExportAsync(PartExportContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        database.JoinTransfer(context.Session.Connection, context.Session.Transaction);

        var folders = await context.Archive.WriteLinesAsync(PartName, "folders", Folders(context, cancellationToken), cancellationToken).ConfigureAwait(false);
        context.Count(ArchiveKinds.Folder, folders);

        // 070 (contracts/site-archive-media.md): the site's preset list, only when it saved one.
        var presets = await database.ImagePresetLists.AsNoTracking().FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (presets is not null)
        {
            var entries = JsonSerializer.Deserialize<JsonElement>(ImagePresetList.FromJson(presets.Entries).ToJson());
            await context.Archive.WriteLinesAsync(PartName, PresetsEntry, One(new MediaPresetsRow(entries)), cancellationToken).ConfigureAwait(false);
        }

        var derivations = await database.FileDerivations.AsNoTracking().ToDictionaryAsync(d => d.FileId, cancellationToken).ConfigureAwait(false);

        var total = await database.MediaFiles.CountAsync(cancellationToken).ConfigureAwait(false);
        var files = new List<MediaFile>(capacity: Math.Min(total, 10_000));
        long written = 0;
        long bytes = 0;

        // Bytes first, so each file's row can say whether its bytes are in the archive and give
        // their hash. Rows are listed by id, the order of their entries.
        var included = new Dictionary<Guid, string>();
        await foreach (var file in database.MediaFiles.AsNoTracking().OrderBy(f => f.Id).AsAsyncEnumerable().WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            context.Authors.Add(file.UploadedBy);
            context.Authors.Add(file.ReplacedBy);

            var stored = await storage.OpenReadAsync(new StorageKey(file.StorageKey), cancellationToken).ConfigureAwait(false);
            if (stored is null)
            {
                context.Problem("transfer.media_missing", ArchiveKinds.MediaFile, file.Id);
            }
            else
            {
                await using (stored)
                {
                    var entry = await context.Archive.WriteMediaAsync(file.Id, stored.Content, cancellationToken).ConfigureAwait(false);
                    included[file.Id] = entry.Sha256;
                    bytes += entry.Length;
                }
            }

            files.Add(file);
            written++;
            context.Progress.Report(total == 0 ? 1 : (double)written / total);
        }

        await context.Archive.WriteLinesAsync(PartName, "files", Rows(files, included, derivations), cancellationToken).ConfigureAwait(false);
        context.Count(ArchiveKinds.MediaFile, files.Count);
        context.Count("media_bytes", bytes);
    }

    private async IAsyncEnumerable<MediaFolderRow> Folders(PartExportContext context, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var folder in database.Folders.AsNoTracking().OrderBy(f => f.CreatedAtUtc).ThenBy(f => f.Id).AsAsyncEnumerable().WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            context.Authors.Add(folder.CreatedBy);
            yield return new MediaFolderRow(folder.Id, folder.ParentId, folder.Name, folder.CreatedAtUtc, folder.CreatedBy);
        }
    }

    private static async IAsyncEnumerable<MediaFileRow> Rows(
        IEnumerable<MediaFile> files, IReadOnlyDictionary<Guid, string> included, IReadOnlyDictionary<Guid, FileDerivation> derivations)
    {
        foreach (var f in files)
        {
            var hash = included.GetValueOrDefault(f.Id);
            var derivation = derivations.GetValueOrDefault(f.Id);
            yield return new MediaFileRow(
                f.Id,
                f.FolderId,
                f.FileName,
                f.ContentType,
                f.Extension,
                f.SizeBytes,
                hash,
                f.AltText,
                f.Width,
                f.Height,
                f.IsAnimated,
                f.ContentVersion,
                f.UploadedAtUtc,
                f.UploadedBy,
                f.ReplacedAtUtc,
                f.ReplacedBy,
                hash is null ? MediaFileRow.Missing : MediaFileRow.Included,
                derivation is null ? null : MediaDerivationRow.From(derivation));
        }

        await Task.CompletedTask.ConfigureAwait(false);
    }

    private static async IAsyncEnumerable<T> One<T>(T row)
    {
        yield return row;
        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    /// The SHA-256 of a stored original, lower-case hex, as the archive writes it. It is hashed on
    /// the low-priority thread, so visitors come first (020 SC-002).
    /// </summary>
    internal static async Task<string> HashAsync(Stream content, CancellationToken cancellationToken) =>
        Convert.ToHexStringLower(await LowPriorityCpu.Sha256Async(content, cancellationToken).ConfigureAwait(false));
}

/// <summary><c>parts/media/folders.jsonl</c>: one folder.</summary>
internal sealed record MediaFolderRow(Guid Id, Guid? ParentId, string Name, DateTimeOffset CreatedAtUtc, Guid CreatedBy);

/// <summary><c>parts/media/files.jsonl</c>: one file record.</summary>
internal sealed record MediaFileRow(
    Guid Id,
    Guid? FolderId,
    string FileName,
    string ContentType,
    string Extension,
    long SizeBytes,
    string? Sha256,
    string? AltText,
    int? Width,
    int? Height,
    bool IsAnimated,
    int ContentVersion,
    DateTimeOffset UploadedAtUtc,
    Guid UploadedBy,
    DateTimeOffset? ReplacedAtUtc,
    Guid? ReplacedBy,
    string Bytes,
    MediaDerivationRow? Derivation = null)
{
    public const string Included = "included";
    public const string Missing = "missing";
}

/// <summary>The one line of <c>parts/media/image-presets.jsonl</c>: the list as stored (070 data-model.md §6).</summary>
internal sealed record MediaPresetsRow(JsonElement Entries);

/// <summary>What a cropped file was made from, as archived (070 contracts/site-archive-media.md).</summary>
internal sealed record MediaDerivationRow(
    Guid? SourceFileId,
    int SourceContentVersion,
    int SourceWidth,
    int SourceHeight,
    string? PresetKey,
    Guid? PresetId,
    string? PresetName,
    MediaAreaRow Area,
    MediaSizeRow? Target,
    bool Enlarged,
    string Format,
    DateTimeOffset CreatedAtUtc)
{
    public static MediaDerivationRow From(FileDerivation d)
    {
        ArgumentNullException.ThrowIfNull(d);
        return new(
            d.SourceFileId,
            d.SourceContentVersion,
            d.SourceWidth,
            d.SourceHeight,
            d.PresetKey,
            d.PresetId,
            d.PresetName,
            new MediaAreaRow(d.AreaX, d.AreaY, d.AreaWidth, d.AreaHeight),
            d.TargetWidth is { } w && d.TargetHeight is { } h ? new MediaSizeRow(w, h) : null,
            d.Enlarged,
            d.Format,
            d.CreatedAtUtc);
    }
}

internal sealed record MediaAreaRow(int X, int Y, int Width, int Height);

internal sealed record MediaSizeRow(int Width, int Height);
