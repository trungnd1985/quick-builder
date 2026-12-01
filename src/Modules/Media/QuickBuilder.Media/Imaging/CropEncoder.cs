using NetVips;
using QuickBuilder.Media.Domain;

namespace QuickBuilder.Media.Imaging;

/// <summary>
/// One crop to make: an area of the source's upright image, the exact size to make it, and the
/// type to save it as (070 research IP-04). The size comes from <see cref="CropPlan.Resolve"/>.
/// </summary>
internal sealed record CropJob(MediaFileType SourceType, CropArea Area, int Width, int Height, MediaFileType OutputType);

/// <summary>Makes the bytes of a cropped image (070 FR-006, research IP-04).</summary>
internal interface ICropEncoder
{
    /// <summary>
    /// The crop, encoded. Throws <see cref="OperationCanceledException"/> when cancelled and
    /// <see cref="CropEncodingException"/> when the image cannot be cropped.
    /// </summary>
    Task<byte[]> EncodeAsync(Stream original, CropJob job, CancellationToken cancellationToken);
}

/// <summary>An image that libvips could not crop.</summary>
internal sealed class CropEncodingException : Exception
{
    public CropEncodingException()
    {
    }

    public CropEncodingException(string message) : base(message)
    {
    }

    public CropEncodingException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// The crop pipeline over libvips (070 research IP-04), inside the same hardened runtime as
/// variants (013 MV-09).
/// </summary>
/// <remarks>
/// <list type="number">
/// <item><b>Load.</b> JPEG decodes at 1/2, 1/4 or 1/8 size when the result is that much smaller
/// than the area (<see cref="CropPlan.ShrinkFor"/>), so a 24-megapixel photo is cheap to crop
/// small. Images that only need a left-right flip to stand upright (orientation 1 or 2) are read
/// top to bottom; the rest need random access to turn.</item>
/// <item><b>Upright.</b> <c>autorot</c> applies the EXIF orientation, so the area is in the space
/// the member saw.</item>
/// <item><b>Crop and resize.</b> <c>extract_area</c>, then Lanczos3 to the exact size (never
/// resampled for a free crop).</item>
/// <item><b>Colour.</b> An embedded ICC profile is honoured and the result converted to sRGB, so
/// colours survive dropping the profile.</item>
/// <item><b>Save.</b> JPEG cannot hold transparency, so alpha is flattened onto white; PNG and
/// WebP keep it. <see cref="ImageSaveSettings"/> saves with <c>keep: none</c>.</item>
/// </list>
/// The original is read whole into memory: it is at most <c>Media:MaxFileSizeBytes</c>, and
/// libvips needs to read its header before choosing how to load it.
/// </remarks>
internal sealed class CropEncoder(ImagingRuntime runtime) : ICropEncoder
{
    public async Task<byte[]> EncodeAsync(Stream original, CropJob job, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(job);

        // Constructing the runtime applied the loader restrictions; keep the dependency explicit.
        _ = runtime;

        using var buffer = new MemoryStream();
        await original.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        var bytes = buffer.ToArray();

        return await Task.Run(() => Encode(bytes, job, allowShrink: true, cancellationToken), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The pipeline, synchronous. <paramref name="allowShrink"/> is for tests comparing against a full decode.</summary>
    internal static byte[] Encode(byte[] original, CropJob job, bool allowShrink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(job);
        cancellationToken.ThrowIfCancellationRequested();

        if (!ImageSaveSettings.Writes(job.OutputType))
        {
            throw new CropEncodingException($"'{job.OutputType.Mime}' is not a format crops are saved in.");
        }

        try
        {
            int orientation;
            using (var header = Image.NewFromBuffer(original, access: Enums.Access.Sequential))
            {
                orientation = header.GetTypeOf("orientation") != IntPtr.Zero ? (int)header.Get("orientation") : 1;
            }

            var shrink = allowShrink && job.SourceType.Mime == "image/jpeg"
                ? CropPlan.ShrinkFor(job.Area, job.Width, job.Height)
                : 1;
            var access = orientation is 1 or 2 ? Enums.Access.Sequential : Enums.Access.Random;

            using var loaded = shrink > 1
                ? Image.NewFromBuffer(original, access: access, kwargs: new VOption { { "shrink", shrink } })
                : Image.NewFromBuffer(original, access: access);
            loaded.SetProgress(new Progress<int>(_ => { }), cancellationToken);

            using var upright = loaded.Autorot();
            var area = CropPlan.Scale(job.Area, shrink, upright.Width, upright.Height);

            using var cropped = upright.ExtractArea(area.X, area.Y, area.Width, area.Height);
            using var sized = Resize(cropped, job.Width, job.Height);
            using var srgb = ToSrgb(sized);
            using var saveable = job.OutputType.Mime == "image/jpeg" && srgb.HasAlpha()
                ? srgb.Flatten(background: [.. Enumerable.Repeat(255.0, srgb.Bands - 1)])
                : srgb.Copy();

            var bytes = ImageSaveSettings.Save(saveable, job.OutputType);
            cancellationToken.ThrowIfCancellationRequested();
            return bytes;
        }
        catch (VipsException ex) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException("The crop was cancelled.", ex, cancellationToken);
        }
        catch (VipsException ex)
        {
            throw new CropEncodingException("The image could not be cropped.", ex);
        }
    }

    /// <summary>Exactly <paramref name="width"/> × <paramref name="height"/>; untouched when it already is.</summary>
    private static Image Resize(Image image, int width, int height)
    {
        if (image.Width == width && image.Height == height)
        {
            return image.Copy();
        }

        using var resized = image.Resize(
            (double)width / image.Width,
            kernel: Enums.Kernel.Lanczos3,
            vscale: (double)height / image.Height);

        // libvips rounds the output size; pin it to the exact size asked for.
        return resized.Width == width && resized.Height == height
            ? resized.Copy()
            : resized.Gravity(Enums.CompassDirection.Centre, width, height, extend: Enums.Extend.Copy);
    }

    /// <summary>Converted to sRGB from its embedded profile, or from its colour space when it has none.</summary>
    private static Image ToSrgb(Image image)
    {
        if (image.GetTypeOf("icc-profile-data") != IntPtr.Zero)
        {
            return image.IccTransform("srgb", embedded: true, intent: Enums.Intent.Relative);
        }

        return image.Interpretation is Enums.Interpretation.Srgb or Enums.Interpretation.Bw or Enums.Interpretation.Rgb16 or Enums.Interpretation.Grey16
            ? image.Copy()
            : image.Colourspace(Enums.Interpretation.Srgb);
    }
}
