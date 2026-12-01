using NetVips;
using QuickBuilder.Media.Domain;

namespace QuickBuilder.Media.Imaging;

/// <summary>
/// How every image the module produces is saved, by format (013 research MV-11; 070 research
/// IP-04): variants and crops share these settings so they cannot drift apart.
/// </summary>
/// <remarks>
/// Each save uses <c>keep: none</c>, so no EXIF, GPS, XMP or ICC data is written (013 FR-023,
/// 070 FR-006). Callers convert to sRGB first, so dropping the profile keeps the colours. The
/// settings are fixed, not configurable (Principle XI); golden size tests catch drift.
/// </remarks>
internal static class ImageSaveSettings
{
    /// <summary>
    /// <paramref name="image"/> encoded as <paramref name="type"/>. Throws
    /// <see cref="ArgumentException"/> for a type that is not a still image format the module writes.
    /// </summary>
    public static byte[] Save(Image image, MediaFileType type)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(type);

        return type.Mime switch
        {
            "image/jpeg" => image.JpegsaveBuffer(q: 80, optimizeCoding: true, interlace: true, keep: Enums.ForeignKeep.None),
            "image/png" => image.PngsaveBuffer(compression: 6, keep: Enums.ForeignKeep.None),
            "image/webp" => image.WebpsaveBuffer(q: 80, effort: 4, keep: Enums.ForeignKeep.None),
            "image/avif" => image.HeifsaveBuffer(q: 55, compression: Enums.ForeignHeifCompression.Av1, effort: 2, keep: Enums.ForeignKeep.None),
            _ => throw new ArgumentException($"'{type.Mime}' is not a format images are saved in.", nameof(type)),
        };
    }

    /// <summary>Whether <see cref="Save"/> writes <paramref name="type"/>.</summary>
    public static bool Writes(MediaFileType type) =>
        type?.Mime is "image/jpeg" or "image/png" or "image/webp" or "image/avif";
}
