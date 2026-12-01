using Microsoft.Extensions.Logging.Abstractions;
using NetVips;
using QuickBuilder.Media.Domain;
using QuickBuilder.Media.Imaging;
using QuickBuilder.TestFixtures.Media;

namespace QuickBuilder.UnitTests.Media;

/// <summary>
/// What a crop is: the area the member saw, upright, at exactly the size asked for, in the format
/// asked for, without embedded camera details or location, in sRGB, with transparency kept where
/// the format allows it (070 FR-006, FR-006a, research IP-04).
/// </summary>
public sealed class CropEncodingGoldenTests
{
    private static readonly ImagingRuntime Runtime = new(NullLogger<ImagingRuntime>.Instance);
    private static readonly CropEncoder Encoder = new(Runtime);

    /// <summary>JPEG at quality 80 moves flat colours a little; this is far below the gap between any two quadrants.</summary>
    private const double ColourTolerance = 20;

    public static TheoryData<int> Orientations => [1, 2, 3, 4, 5, 6, 7, 8];

    [Theory]
    [MemberData(nameof(Orientations))]
    public async Task Every_orientation_is_cropped_from_the_upright_image(int orientation)
    {
        var w = ImageFixtures.QuadrantWidth;
        var h = ImageFixtures.QuadrantHeight;
        var source = ImageFixtures.OrientedPhoto(orientation);

        // Each quadrant, as the member saw it, cropped free (no resampling) into a PNG.
        var quadrants = new[] { new CropArea(0, 0, w, h), new CropArea(w, 0, w, h), new CropArea(0, h, w, h), new CropArea(w, h, w, h) };
        for (var q = 0; q < 4; q++)
        {
            var bytes = await Encoder.EncodeAsync(new MemoryStream(source), Job(MediaFileType.Jpeg, quadrants[q], w, h, MediaFileType.Png), CancellationToken.None);

            using var image = Image.NewFromBuffer(bytes);
            Assert.Equal((w, h), (image.Width, image.Height));
            AssertColour(ImageFixtures.QuadrantColours[q], Mean(image), $"orientation {orientation}, quadrant {q}");
        }
    }

    [Fact]
    public async Task A_rotated_photo_is_cropped_in_its_displayed_space()
    {
        // Stored 1,200 × 800 with orientation 6: displayed 800 × 1,200. The area is in displayed pixels.
        var bytes = await Encoder.EncodeAsync(
            new MemoryStream(ImageFixtures.RotatedPhoto), Job(MediaFileType.Jpeg, new CropArea(0, 300, 800, 250), 400, 125, MediaFileType.Jpeg), CancellationToken.None);

        using var image = Image.NewFromBuffer(bytes);
        Assert.Equal((400, 125), (image.Width, image.Height));
    }

    [Theory]
    [InlineData(1920, 600)]
    [InlineData(1200, 630)]
    [InlineData(1080, 1080)]
    [InlineData(728, 90)]
    [InlineData(400, 400)]
    public async Task Results_are_exactly_the_size_asked_for(int width, int height)
    {
        // The largest area of the target's shape in the 6,000 × 4,000 photo.
        var areaWidth = Math.Min(6000, 4000 * width / height);
        var areaHeight = (int)Math.Round((double)areaWidth * height / width, MidpointRounding.AwayFromZero);
        var area = new CropArea(0, 0, areaWidth, areaHeight);

        var bytes = await Encoder.EncodeAsync(new MemoryStream(ImageFixtures.LargePhoto), Job(MediaFileType.Jpeg, area, width, height, MediaFileType.Jpeg), CancellationToken.None);

        using var image = Image.NewFromBuffer(bytes);
        Assert.Equal((width, height), (image.Width, image.Height));
    }

    [Fact]
    public async Task Enlarging_a_small_area_makes_the_exact_size()
    {
        var bytes = await Encoder.EncodeAsync(
            new MemoryStream(ImageFixtures.Logo), Job(MediaFileType.Png, new CropArea(0, 0, 400, 400), 1080, 1080, MediaFileType.Png), CancellationToken.None);

        using var image = Image.NewFromBuffer(bytes);
        Assert.Equal((1080, 1080), (image.Width, image.Height));
    }

    [Fact]
    public async Task Shrink_on_load_gives_the_same_picture_as_a_full_decode()
    {
        var area = new CropArea(0, 1250, 6000, 1875);
        var job = Job(MediaFileType.Jpeg, area, 1920, 600, MediaFileType.Png);

        var shrunk = await Encoder.EncodeAsync(new MemoryStream(ImageFixtures.LargePhoto), job, CancellationToken.None);
        var full = CropEncoder.Encode(ImageFixtures.LargePhoto, job, allowShrink: false, CancellationToken.None);

        using var a = Image.NewFromBuffer(shrunk);
        using var b = Image.NewFromBuffer(full);
        Assert.Equal((b.Width, b.Height), (a.Width, a.Height));

        // The fixture is noise, so compare blurred: the two decoders differ only in fine detail.
        using var difference = (a.Gaussblur(2) - b.Gaussblur(2)).Abs();
        Assert.True(difference.Avg() < 6, $"Mean difference {difference.Avg():F2}.");
    }

    [Fact]
    public async Task A_free_crop_is_the_area_itself_without_resampling()
    {
        var area = new CropArea(100, 50, 300, 200);

        var bytes = await Encoder.EncodeAsync(new MemoryStream(ImageFixtures.Logo), Job(MediaFileType.Png, area, 300, 200, MediaFileType.Png), CancellationToken.None);

        using var result = Image.NewFromBuffer(bytes);
        using var source = Image.NewFromBuffer(ImageFixtures.Logo);
        using var expected = source.ExtractArea(100, 50, 300, 200);
        Assert.Equal(0, (result - expected).Abs().Max());
    }

    [Fact]
    public async Task Results_carry_no_embedded_metadata()
    {
        var bytes = await Encoder.EncodeAsync(
            new MemoryStream(ImageFixtures.RotatedPhoto), Job(MediaFileType.Jpeg, new CropArea(0, 0, 800, 800), 400, 400, MediaFileType.Jpeg), CancellationToken.None);

        using var image = Image.NewFromBuffer(bytes);
        Assert.Equal(IntPtr.Zero, image.GetTypeOf("exif-data"));
        Assert.Equal(IntPtr.Zero, image.GetTypeOf("xmp-data"));
        Assert.Equal(IntPtr.Zero, image.GetTypeOf("icc-profile-data"));
        Assert.Equal(IntPtr.Zero, image.GetTypeOf("orientation"));
    }

    [Fact]
    public async Task A_colour_profile_is_converted_to_srgb_and_then_dropped()
    {
        var bytes = await Encoder.EncodeAsync(
            new MemoryStream(ImageFixtures.IccTaggedJpeg), Job(MediaFileType.Jpeg, new CropArea(0, 0, 600, 400), 600, 400, MediaFileType.Png), CancellationToken.None);

        using var result = Image.NewFromBuffer(bytes);
        Assert.Equal(IntPtr.Zero, result.GetTypeOf("icc-profile-data"));

        using var source = Image.NewFromBuffer(ImageFixtures.IccTaggedJpeg);
        Assert.NotEqual(IntPtr.Zero, source.GetTypeOf("icc-profile-data"));
        using var srgb = source.IccTransform("srgb", embedded: true);
        using var difference = (result.Gaussblur(2) - srgb.Gaussblur(2)).Abs();
        Assert.True(difference.Avg() < 3, $"Mean difference from the sRGB conversion: {difference.Avg():F2}.");
    }

    [Fact]
    public async Task Png_and_webp_keep_transparency()
    {
        foreach (var output in new[] { MediaFileType.Png, MediaFileType.WebP })
        {
            var bytes = await Encoder.EncodeAsync(
                new MemoryStream(ImageFixtures.Logo), Job(MediaFileType.Png, new CropArea(0, 0, 400, 400), 200, 200, output), CancellationToken.None);

            using var image = Image.NewFromBuffer(bytes);
            Assert.True(image.HasAlpha(), output.Mime);
        }
    }

    [Fact]
    public async Task Jpeg_from_a_transparent_image_is_flattened_onto_white()
    {
        // The logo's alpha ramps from 0 at its left edge: fully transparent there.
        var bytes = await Encoder.EncodeAsync(
            new MemoryStream(ImageFixtures.Logo), Job(MediaFileType.Png, new CropArea(0, 0, 400, 400), 400, 400, MediaFileType.Jpeg), CancellationToken.None);

        using var image = Image.NewFromBuffer(bytes);
        Assert.False(image.HasAlpha());
        using var leftEdge = image.ExtractArea(0, 0, 4, 400);
        AssertColour([255, 255, 255], Mean(leftEdge), "left edge");
    }

    [Fact]
    public async Task A_jpeg_can_become_png_or_webp()
    {
        foreach (var (output, loader) in new[] { (MediaFileType.Png, "pngload"), (MediaFileType.WebP, "webpload") })
        {
            var bytes = await Encoder.EncodeAsync(
                new MemoryStream(ImageFixtures.RotatedPhoto), Job(MediaFileType.Jpeg, new CropArea(0, 0, 800, 800), 300, 300, output), CancellationToken.None);

            using var image = Image.NewFromBuffer(bytes);
            Assert.StartsWith(loader, (string)image.Get("vips-loader"), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_cancelled_crop_stops()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Encoder.EncodeAsync(
            new MemoryStream(ImageFixtures.LargePhoto), Job(MediaFileType.Jpeg, new CropArea(0, 0, 6000, 4000), 3000, 2000, MediaFileType.Jpeg), cancelled.Token));
    }

    private static CropJob Job(MediaFileType source, CropArea area, int width, int height, MediaFileType output) =>
        new(source, area, width, height, output);

    private static double[] Mean(Image image)
    {
        using var rgb = image.HasAlpha() ? image.Flatten(background: [255, 255, 255]) : image.Copy();
        return [.. Enumerable.Range(0, 3).Select(b => rgb[b].Avg())];
    }

    private static void AssertColour(double[] expected, double[] actual, string what)
    {
        for (var band = 0; band < 3; band++)
        {
            Assert.True(
                Math.Abs(expected[band] - actual[band]) <= ColourTolerance,
                $"{what}: expected ({string.Join(", ", expected)}), got ({string.Join(", ", actual.Select(v => v.ToString("F0", System.Globalization.CultureInfo.InvariantCulture)))}).");
        }
    }
}
