using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuickBuilder.IntegrationTests.Infrastructure;
using QuickBuilder.Media.Infrastructure;
using QuickBuilder.Shared.Infrastructure.MultiSite;
using QuickBuilder.TestFixtures.Media;

namespace QuickBuilder.IntegrationTests.Media;

/// <summary>
/// What a cropped file was made from, as either file changes (070 FR-013, FR-013a; data-model.md §3
/// lifecycle; research IP-12): information only, never a tie between the two files' lifetimes.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class DerivationLifecycleTests(DatabaseFixture database)
{
    [Fact]
    public async Task Moving_alt_text_trash_and_restore_keep_the_record()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "derivation-keep");
        var (original, crop) = await CropAsync(scenario);
        Assert.True((await MediaApi.DeleteAsync(scenario.Admin, scenario.SiteA, crop)).IsSuccessStatusCode);
        Assert.Equal(1, await DerivationRows(scenario));
        var restored = await scenario.Admin.PostAsJsonAsync(
            new Uri($"/api/v1/media/sites/{scenario.SiteA}/trash/restore", UriKind.Relative),
            new { entries = new[] { new { id = crop, confirmedAddress = "top" } } });
        Assert.True(restored.IsSuccessStatusCode, await restored.Content.ReadAsStringAsync());
        Assert.Equal(original, (await Derivation(scenario, crop)).GetProperty("source").GetProperty("id").GetGuid());

        var folder = await LibraryApi.CreateFolderOkAsync(scenario.Admin, scenario.SiteA, "Banners");
        Assert.True((await LibraryApi.MoveAsync(scenario.Admin, scenario.SiteA, [crop], folder.Id)).IsSuccessStatusCode);
        Assert.True((await LibraryApi.SetAltTextAsync(scenario.Admin, scenario.SiteA, crop, "A banner")).IsSuccessStatusCode);
        Assert.Equal(original, (await Derivation(scenario, crop)).GetProperty("source").GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Replacing_the_crop_s_own_contents_removes_its_record()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "derivation-replace-crop");
        var (_, crop) = await CropAsync(scenario);

        var replaced = await ReplaceFileApiTests.ReplaceAsync(scenario.Admin, scenario.SiteA, crop, 1, "other.jpg", ImageFixtures.RotatedPhoto);
        Assert.Equal(HttpStatusCode.OK, replaced.StatusCode);

        var file = await CropImageApiTests.Json(await LibraryApi.GetFileAsync(scenario.Admin, scenario.SiteA, crop));
        Assert.Equal(JsonValueKind.Null, file.GetProperty("derivation").ValueKind);
        Assert.Equal(0, await DerivationRows(scenario));
    }

    [Fact]
    public async Task Changes_to_the_original_leave_the_crop_as_it_is()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "derivation-original");
        var (original, crop) = await CropAsync(scenario);
        var cropBytes = await File.ReadAllBytesAsync(scenario.ObjectPath(scenario.SiteA, crop));

        // Replaced: still named, still linked.
        var replaced = await ReplaceFileApiTests.ReplaceAsync(scenario.Admin, scenario.SiteA, original, 1, "team-v2.jpg", ImageFixtures.RotatedPhoto);
        Assert.Equal(HttpStatusCode.OK, replaced.StatusCode);
        var afterReplace = await Derivation(scenario, crop);
        Assert.Equal("team.jpg", afterReplace.GetProperty("source").GetProperty("fileName").GetString());
        Assert.Equal(1, afterReplace.GetProperty("sourceContentVersion").GetInt32());

        // In the trash: no longer shown as a source.
        Assert.True((await MediaApi.DeleteAsync(scenario.Admin, scenario.SiteA, original)).IsSuccessStatusCode);
        Assert.Equal(JsonValueKind.Null, (await Derivation(scenario, crop)).GetProperty("source").ValueKind);

        // Purged: the record stays, and the crop's bytes are untouched.
        var purged = await scenario.Admin.PostAsJsonAsync(
            new Uri($"/api/v1/media/sites/{scenario.SiteA}/trash/purge", UriKind.Relative), new { ids = new[] { original } });
        Assert.True(purged.IsSuccessStatusCode, await purged.Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.Null, (await Derivation(scenario, crop)).GetProperty("source").ValueKind);
        Assert.Equal(cropBytes, await File.ReadAllBytesAsync(scenario.ObjectPath(scenario.SiteA, crop)));
    }

    [Fact]
    public async Task Purging_the_crop_removes_its_record()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "derivation-purge-crop");
        var (_, crop) = await CropAsync(scenario);

        Assert.True((await MediaApi.DeleteAsync(scenario.Admin, scenario.SiteA, crop)).IsSuccessStatusCode);
        var purged = await scenario.Admin.PostAsJsonAsync(
            new Uri($"/api/v1/media/sites/{scenario.SiteA}/trash/purge", UriKind.Relative), new { ids = new[] { crop } });
        Assert.True(purged.IsSuccessStatusCode, await purged.Content.ReadAsStringAsync());

        Assert.Equal(0, await DerivationRows(scenario));
    }

    private static async Task<(Guid Original, Guid Crop)> CropAsync(MediaScenario scenario)
    {
        var original = await LibraryApi.UploadNamedAsync(scenario.Admin, scenario.SiteA, "team.jpg", ImageFixtures.LargePhoto, "image/jpeg");
        var crop = await CropImageApiTests.Json(await CropApi.CropAsync(
            scenario.Admin, scenario.SiteA, original.Id, CropApi.Request(1, (0, 1250, 6000, 1875), CropApi.Preset("banner"))));
        return (original.Id, crop.GetProperty("id").GetGuid());
    }

    private static async Task<JsonElement> Derivation(MediaScenario scenario, Guid fileId) =>
        (await CropImageApiTests.Json(await LibraryApi.GetFileAsync(scenario.Admin, scenario.SiteA, fileId))).GetProperty("derivation");

    private static async Task<int> DerivationRows(MediaScenario scenario)
    {
        await using var scope = scenario.App.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<MediaDbContext>().FileDerivations
            .AcrossAllSites("Test inspection of derivation rows.")
            .CountAsync();
    }
}
