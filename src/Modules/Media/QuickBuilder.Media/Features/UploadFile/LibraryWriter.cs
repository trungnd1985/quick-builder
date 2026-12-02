using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using QuickBuilder.Media.Contracts;
using QuickBuilder.Media.Domain;
using QuickBuilder.Media.Infrastructure;
using QuickBuilder.Media.Variants;
using QuickBuilder.Shared.Kernel.Results;

namespace QuickBuilder.Media.Features.UploadFile;

/// <summary>What to record for bytes <see cref="UploadPipeline"/> has stored.</summary>
/// <param name="FileId">The new file's id; its storage key was made from it.</param>
/// <param name="FallBackToTopLevel">
/// When the folder is deleted while the bytes were being stored, record the file at the top
/// level instead of refusing (070 research IP-05). Uploads refuse; crops fall back.
/// </param>
internal sealed record LibraryEntry(
    StoredUpload Upload,
    Guid FileId,
    Guid SiteId,
    Guid UserId,
    Guid? FolderId,
    string PathBase,
    string? AltText = null,
    bool FallBackToTopLevel = false);

/// <summary>A file just recorded in the library.</summary>
internal sealed record LibraryAddition(MediaFile File, MediaFileDto Dto, bool PlacedAtTopLevel);

/// <summary>
/// Records stored bytes as a library file: the one write path for uploads and crops (003 FR-011,
/// FR-012; 013 MV-13; 070 research IP-05).
/// </summary>
/// <remarks>
/// A file appears in the library, and is served, only once its row is saved. If the save fails
/// the bytes are removed straight away; if even that fails, the orphan sweep removes them later.
/// <paramref name="sameSave"/> lets a caller add rows of its own (a crop's derivation) to the
/// same save, so they are recorded together or not at all.
/// </remarks>
internal sealed class LibraryWriter(
    MediaDbContext database,
    UploadPipeline pipeline,
    MediaFileMapper mapper,
    ThumbnailQueue thumbnails,
    TimeProvider clock,
    ILogger<LibraryWriter> logger)
{
    private const string FolderForeignKey = "fk_media_files_folder";

    public async Task<Result<LibraryAddition>> AddAsync(
        LibraryEntry entry,
        CancellationToken cancellationToken,
        Action<MediaFile>? sameSave = null)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var upload = entry.Upload;
        var file = MediaFile.Create(
            entry.FileId,
            entry.SiteId,
            upload.FileName,
            upload.Type,
            upload.Extension,
            upload.SizeBytes,
            clock.GetUtcNow(),
            entry.UserId,
            upload.Key.Value,
            entry.FolderId,
            upload.Metadata,
            upload.MetadataState);

        if (entry.AltText is not null)
        {
            var alt = file.SetAltText(entry.AltText);
            if (alt.IsFailure)
            {
                await pipeline.RemoveAsync(upload.Key, CancellationToken.None).ConfigureAwait(false);
                return Result.Failure<LibraryAddition>(alt.Error);
            }
        }

        database.MediaFiles.Add(file);
        sameSave?.Invoke(file);

        var placedAtTopLevel = false;
        try
        {
            try
            {
                await database.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateException ex) when (IsFolderGone(ex) && entry.FallBackToTopLevel && file.FolderId is not null)
            {
                file.MoveTo(null);
                placedAtTopLevel = true;
                await database.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (DbUpdateException ex) when (IsFolderGone(ex))
        {
            // The folder was deleted while the bytes were arriving.
            await pipeline.RemoveAsync(upload.Key, CancellationToken.None).ConfigureAwait(false);
            DetachAdded();
            return Result.Failure<LibraryAddition>(MediaErrors.FolderNotFound);
        }
        catch
        {
            await pipeline.RemoveAsync(upload.Key, CancellationToken.None).ConfigureAwait(false);
            DetachAdded();
            throw;
        }

        // Identifiers only: a file's name can itself be personal data (FR-030).
        logger.LogInformation(
            "Media file {MediaFileId} ({ContentType}, {SizeBytes} bytes) added to site {SiteId}.",
            file.Id, upload.Type.Mime, upload.SizeBytes, entry.SiteId);

        // 013 MV-13: the thumbnail is produced right after, without holding up this answer.
        thumbnails.Enqueue(file);

        var dto = await mapper.MapAsync([file], entry.SiteId, entry.PathBase, checkAvailability: false, cancellationToken)
            .ConfigureAwait(false);
        return Result.Success(new LibraryAddition(file, dto[0], placedAtTopLevel));
    }

    private static bool IsFolderGone(DbUpdateException ex) => ex.InnerException is PostgresException
    {
        SqlState: PostgresErrorCodes.ForeignKeyViolation,
        ConstraintName: FolderForeignKey,
    };

    /// <summary>Stops tracking what a failed save added, so the context can be used again.</summary>
    private void DetachAdded()
    {
        foreach (var tracked in database.ChangeTracker.Entries().Where(e => e.State == EntityState.Added).ToList())
        {
            tracked.State = EntityState.Detached;
        }
    }
}
