using System.Diagnostics;
using System.Net;
using System.Text.Json;
using QuickBuilder.IntegrationTests.Infrastructure;
using QuickBuilder.TestFixtures.Media;
using Xunit.Abstractions;

namespace QuickBuilder.IntegrationTests.Media;

/// <summary>
/// How fast crops are, and that they do not crowd out the rest of the admin (070 SC-002, SC-005;
/// research IP-04, IP-08). Timings are only meaningful on the reference compose (2 vCPU, 4 GB),
/// so these run in the Performance category CI runs on its own.
/// </summary>
[Collection(DatabaseCollection.Name)]
[Trait("Category", "Performance")]
public sealed class CropLatencyTests(DatabaseFixture database, ITestOutputHelper output)
{
    private static readonly TimeSpan SaveTarget = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan DialogImageTarget = TimeSpan.FromSeconds(2);

    [Fact]
    public async Task A_24_megapixel_photo_crops_to_a_banner_within_five_seconds()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "crop-latency");
        var original = await LibraryApi.UploadNamedAsync(scenario.Admin, scenario.SiteA, "big.jpg", ImageFixtures.LargePhoto, "image/jpeg");

        var watch = Stopwatch.StartNew();
        var response = await CropApi.CropAsync(scenario.Admin, scenario.SiteA, original.Id, CropApi.Request(1, (0, 1250, 6000, 1875), CropApi.Preset("banner")));
        watch.Stop();

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        output.WriteLine($"Banner from 24 MP JPEG: {watch.ElapsedMilliseconds} ms.");
        Assert.True(watch.Elapsed < SaveTarget, $"The crop took {watch.Elapsed}.");
    }

    [Fact]
    public async Task A_rotated_24_megapixel_photo_crops_within_five_seconds()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "crop-latency-rotated");
        using var source = NetVips.Image.NewFromBuffer(ImageFixtures.LargePhoto);
        using var rotated = source.Mutate(m => m.Set(NetVips.GValue.GIntType, "orientation", 6));
        var bytes = rotated.JpegsaveBuffer(q: 85, keep: NetVips.Enums.ForeignKeep.All);
        var original = await LibraryApi.UploadNamedAsync(scenario.Admin, scenario.SiteA, "rotated.jpg", bytes, "image/jpeg");

        var before = Process.GetCurrentProcess().PeakWorkingSet64;
        var watch = Stopwatch.StartNew();
        var response = await CropApi.CropAsync(scenario.Admin, scenario.SiteA, original.Id, CropApi.Request(1, (0, 0, 4000, 4000), CropApi.Preset("square")));
        watch.Stop();

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        output.WriteLine($"Square from rotated 24 MP JPEG: {watch.ElapsedMilliseconds} ms; peak working set {Process.GetCurrentProcess().PeakWorkingSet64 / (1024 * 1024)} MiB (was {before / (1024 * 1024)} MiB).");
        Assert.True(watch.Elapsed < SaveTarget, $"The crop took {watch.Elapsed}.");
    }

    [Fact]
    public async Task The_dialog_image_is_served_within_two_seconds()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "crop-dialog-image");
        var original = await LibraryApi.UploadNamedAsync(scenario.Admin, scenario.SiteA, "big.jpg", ImageFixtures.LargePhoto, "image/jpeg");
        var dialogImage = original.Variants.Where(v => v.Width <= 1920).MaxBy(v => v.Width)!;

        var watch = Stopwatch.StartNew();
        var response = await scenario.Admin.GetAsync(new Uri(dialogImage.Path, UriKind.Relative));
        watch.Stop();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        output.WriteLine($"The {dialogImage.Width} px dialog image: {watch.ElapsedMilliseconds} ms.");
        Assert.True(watch.Elapsed < DialogImageTarget, $"The dialog image took {watch.Elapsed}.");
    }

    [Fact]
    public async Task Ten_crops_at_once_leave_the_library_answering_and_only_ever_say_busy()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "crop-load");
        var original = await LibraryApi.UploadNamedAsync(scenario.Admin, scenario.SiteA, "big.jpg", ImageFixtures.LargePhoto, "image/jpeg");

        var crops = Enumerable.Range(0, 10)
            .Select(i => CropApi.CropAsync(scenario.Admin, scenario.SiteA, original.Id, CropApi.Request(1, (i * 10, 0, 4000, 4000), CropApi.Preset("square"))))
            .ToList();

        var listings = new List<TimeSpan>();
        while (crops.Any(c => !c.IsCompleted))
        {
            var watch = Stopwatch.StartNew();
            var list = await MediaApi.ListAsync(scenario.Admin, scenario.SiteA);
            listings.Add(watch.Elapsed);
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        }

        var responses = await Task.WhenAll(crops);
        foreach (var response in responses.Where(r => !r.IsSuccessStatusCode))
        {
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal("media.busy", problem.RootElement.GetProperty("errorCode").GetString());
        }

        var p95 = listings.Count == 0 ? TimeSpan.Zero : listings.Order().ElementAt((int)Math.Ceiling(listings.Count * 0.95) - 1);
        output.WriteLine($"{responses.Count(r => r.IsSuccessStatusCode)} crops made, {responses.Count(r => !r.IsSuccessStatusCode)} busy; library listing p95 {p95.TotalMilliseconds:F0} ms over {listings.Count} requests.");
        Assert.True(p95 < TimeSpan.FromSeconds(1), $"Library listing p95 was {p95} while crops ran.");
    }
}
