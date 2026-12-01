using QuickBuilder.Shared.Kernel.MultiSite;

namespace QuickBuilder.Media.Domain;

/// <summary>
/// What a cropped file was made from, and how (070 FR-013, data-model.md §3, research IP-12).
/// </summary>
/// <remarks>
/// <para>
/// Information only: it never ties the two files' lifetimes together. <see cref="SourceFileId"/>
/// has no foreign key, so the original can be replaced, trashed or purged without touching
/// this row. The row goes with its own file (a cascade on purge), and is removed when the
/// cropped file's contents are replaced, because the recipe no longer describes them.
/// </para>
/// <para>
/// <see cref="AttemptId"/> is unique per site: it is what makes retrying a save return the
/// file already made (FR-015, IP-07).
/// </para>
/// </remarks>
internal sealed class FileDerivation : ISiteOwned
{
    public const int MaxPresetKeyLength = 32;

    private FileDerivation()
    {
        Format = string.Empty;
    }

    public Guid FileId { get; private set; }

    public Guid SiteId { get; private set; }

    public Guid AttemptId { get; private set; }

    /// <summary>The original; null after an import that did not carry it.</summary>
    public Guid? SourceFileId { get; private set; }

    public int SourceContentVersion { get; private set; }

    /// <summary>The original's upright size when it was cropped, so "Crop again" can rescale the area.</summary>
    public int SourceWidth { get; private set; }

    public int SourceHeight { get; private set; }

    /// <summary>A built-in preset's key, or null.</summary>
    public string? PresetKey { get; private set; }

    /// <summary>A custom preset's id, or null.</summary>
    public Guid? PresetId { get; private set; }

    /// <summary>A custom preset's name when the crop was made: shown, never looked up.</summary>
    public string? PresetName { get; private set; }

    public int AreaX { get; private set; }

    public int AreaY { get; private set; }

    public int AreaWidth { get; private set; }

    public int AreaHeight { get; private set; }

    /// <summary>The requested size; null for a free crop.</summary>
    public int? TargetWidth { get; private set; }

    public int? TargetHeight { get; private set; }

    public bool Enlarged { get; private set; }

    /// <summary>The requested output format, as its wire name (<see cref="OutputFormats"/>).</summary>
    public string Format { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public static FileDerivation For(
        Guid fileId,
        Guid siteId,
        Guid attemptId,
        Guid? sourceFileId,
        int sourceContentVersion,
        int sourceWidth,
        int sourceHeight,
        string? presetKey,
        Guid? presetId,
        string? presetName,
        CropArea area,
        int? targetWidth,
        int? targetHeight,
        bool enlarged,
        OutputFormat format,
        DateTimeOffset createdAtUtc)
    {
        ArgumentNullException.ThrowIfNull(area);

        if ((targetWidth is null) != (targetHeight is null))
        {
            throw new ArgumentException("A target has both a width and a height, or neither (free crop).", nameof(targetWidth));
        }

        return new FileDerivation
        {
            FileId = fileId,
            SiteId = siteId,
            AttemptId = attemptId,
            SourceFileId = sourceFileId,
            SourceContentVersion = sourceContentVersion,
            SourceWidth = sourceWidth,
            SourceHeight = sourceHeight,
            PresetKey = presetKey,
            PresetId = presetId,
            PresetName = presetName,
            AreaX = area.X,
            AreaY = area.Y,
            AreaWidth = area.Width,
            AreaHeight = area.Height,
            TargetWidth = targetWidth,
            TargetHeight = targetHeight,
            Enlarged = enlarged,
            Format = OutputFormats.Name(format),
            CreatedAtUtc = createdAtUtc,
        };
    }

    /// <summary>The recorded area.</summary>
    public CropArea Area => new(AreaX, AreaY, AreaWidth, AreaHeight);
}
