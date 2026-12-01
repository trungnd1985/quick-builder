using QuickBuilder.Shared.Kernel.MultiSite;

namespace QuickBuilder.Media.Domain;

/// <summary>
/// A site's saved preset list (070 data-model.md §2). A site without a row uses the built-in
/// defaults, so upgrading writes nothing (FR-019, FR-027).
/// </summary>
/// <remarks>
/// <see cref="Entries"/> is the whole ordered list as JSON, read and written only through
/// <see cref="ImagePresetList"/>. <see cref="Revision"/> is the concurrency token: a save
/// against a stale revision is a conflict (FR-022).
/// </remarks>
internal sealed class ImagePresetListRow : ISiteOwned
{
    private ImagePresetListRow()
    {
        Entries = "[]";
    }

    public Guid SiteId { get; private set; }

    /// <summary>The ordered list, as stored: see <see cref="ImagePresetList.ToJson"/>.</summary>
    public string Entries { get; private set; }

    /// <summary>1 for the first save, then one more for each save.</summary>
    public long Revision { get; private set; }

    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public Guid UpdatedBy { get; private set; }

    public static ImagePresetListRow Create(Guid siteId, ImagePresetList list, DateTimeOffset now, Guid actor)
    {
        ArgumentNullException.ThrowIfNull(list);
        return new ImagePresetListRow
        {
            SiteId = siteId,
            Entries = list.ToJson(),
            Revision = 1,
            UpdatedAtUtc = now,
            UpdatedBy = actor,
        };
    }

    /// <summary>Replaces the list and moves to the next revision.</summary>
    public void Replace(ImagePresetList list, DateTimeOffset now, Guid actor)
    {
        ArgumentNullException.ThrowIfNull(list);
        Entries = list.ToJson();
        Revision++;
        UpdatedAtUtc = now;
        UpdatedBy = actor;
    }
}
