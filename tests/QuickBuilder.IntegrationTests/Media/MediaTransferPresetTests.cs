using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using QuickBuilder.IntegrationTests.Infrastructure;
using QuickBuilder.IntegrationTests.Pages;
using QuickBuilder.IntegrationTests.Transfer;
using QuickBuilder.IntegrationTests.Transfer.Fixtures;
using QuickBuilder.Media.Features.Transfer;
using QuickBuilder.TestFixtures.Media;

namespace QuickBuilder.IntegrationTests.Media;

/// <summary>
/// A site's presets and what its crops were made from travel in its archive (070 US5; FR-026;
/// SC-007; contracts/site-archive-media.md).
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class MediaTransferPresetTests(DatabaseFixture database)
{
    [Fact]
    public async Task Presets_and_crop_records_survive_an_export_and_import()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "transfer-presets");
        var list = CropApi.Editable(await CropApi.PresetsOkAsync(scenario.Admin, scenario.SiteA));
        list.Single(p => p!["key"]?.GetValue<string>() == "portrait")!["hidden"] = true;
        list.Insert(0, CropApi.Custom("Product", 800, 800, "png"));
        list.Add(CropApi.Custom("Article header", 1600, 900));
        var saved = await LibraryApi.OkAsync<JsonElement>(await CropApi.SavePresetsAsync(scenario.Admin, scenario.SiteA, 0, list));

        var original = await LibraryApi.UploadNamedAsync(scenario.Admin, scenario.SiteA, "team.jpg", ImageFixtures.LargePhoto, "image/jpeg");
        await CropImageApiTests.Json(await CropApi.CropAsync(
            scenario.Admin, scenario.SiteA, original.Id, CropApi.Request(1, (0, 1250, 6000, 1875), CropApi.Preset("banner"), fileName: "hero.jpg")));

        var (_, archive) = await TransferApi.ExportAsync(scenario.App, scenario.Admin, scenario.SiteA);
        var done = await TransferApi.ImportAsNewSiteAsync(scenario.App, scenario.Admin, archive, "Imported", hostName: "imported.test");
        var imported = done.GetProperty("siteId").GetGuid();

        var presets = await CropApi.PresetsOkAsync(scenario.Admin, imported);
        Assert.Equal(1, presets.GetProperty("revision").GetInt64());
        Assert.Equal(
            saved.GetProperty("presets").EnumerateArray().Select(p => p.ToString()),
            presets.GetProperty("presets").EnumerateArray().Select(p => p.ToString()));

        var files = await LibraryApi.ListAllAsync(scenario.Admin, imported);
        var team = files.Single(f => f.FileName == "team.jpg");
        var hero = files.Single(f => f.FileName == "hero.jpg");
        Assert.NotEqual(original.Id, team.Id);
        Assert.NotNull(hero.Derivation);
        Assert.Equal(team.Id, hero.Derivation!.Source!.Id);
        Assert.Equal("banner", hero.Derivation.Preset!.Key);
        Assert.Equal(1875, hero.Derivation.Area.Height);

        // A new attempt id: retrying a crop of the source site never answers with the imported file.
        var again = await CropImageApiTests.Json(await CropApi.CropAsync(
            scenario.Admin, imported, team.Id, CropApi.Request(1, (0, 1250, 6000, 1875), CropApi.Preset("banner"))));
        Assert.NotEqual(hero.Id, again.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task A_crop_exported_without_its_original_imports_without_a_source()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "transfer-orphan-crop");
        var original = await LibraryApi.UploadNamedAsync(scenario.Admin, scenario.SiteA, "team.jpg", ImageFixtures.LargePhoto, "image/jpeg");
        await CropApi.CropAsync(scenario.Admin, scenario.SiteA, original.Id, CropApi.Request(1, (0, 0, 4000, 4000), CropApi.Preset("square"), fileName: "square.jpg"));
        Assert.True((await MediaApi.DeleteAsync(scenario.Admin, scenario.SiteA, original.Id)).IsSuccessStatusCode);
        var purged = await scenario.Admin.PostAsJsonAsync(
            new Uri($"/api/v1/media/sites/{scenario.SiteA}/trash/purge", UriKind.Relative), new { ids = new[] { original.Id } });
        Assert.True(purged.IsSuccessStatusCode);

        var (_, archive) = await TransferApi.ExportAsync(scenario.App, scenario.Admin, scenario.SiteA);
        var done = await TransferApi.ImportAsNewSiteAsync(scenario.App, scenario.Admin, archive, "Imported", hostName: "imported.test");

        var square = (await LibraryApi.ListAllAsync(scenario.Admin, done.GetProperty("siteId").GetGuid())).Single();
        Assert.NotNull(square.Derivation);
        Assert.Null(square.Derivation!.Source);
    }

    [Fact]
    public async Task A_site_that_never_saved_presets_writes_none_and_imports_with_the_defaults()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "transfer-no-presets");
        await LibraryApi.UploadNamedAsync(scenario.Admin, scenario.SiteA, "team.jpg", ImageFixtures.RotatedPhoto, "image/jpeg");

        var (_, archive) = await TransferApi.ExportAsync(scenario.App, scenario.Admin, scenario.SiteA);
        await using (var reader = await TransferApi.OpenAsync(archive))
        {
            Assert.False(reader.HasLines(MediaArchivePart.PartName, MediaArchivePart.PresetsEntry));
        }

        var done = await TransferApi.ImportAsNewSiteAsync(scenario.App, scenario.Admin, archive, "Imported", hostName: "imported.test");
        var presets = await CropApi.PresetsOkAsync(scenario.Admin, done.GetProperty("siteId").GetGuid());
        Assert.Equal(0, presets.GetProperty("revision").GetInt64());
        Assert.Equal(6, presets.GetProperty("presets").GetArrayLength());
    }

    [Fact]
    public async Task A_restore_replaces_a_preset_list_the_site_saved_since()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "transfer-restore-presets");
        var list = CropApi.Editable(await CropApi.PresetsOkAsync(scenario.Admin, scenario.SiteA));
        list.Insert(0, CropApi.Custom("Product", 800, 800, "png"));
        var saved = await LibraryApi.OkAsync<JsonElement>(await CropApi.SavePresetsAsync(scenario.Admin, scenario.SiteA, 0, list));
        var (_, archive) = await TransferApi.ExportAsync(scenario.App, scenario.Admin, scenario.SiteA);

        // Changed after the backup: the restore must replace this row, which has the same key.
        var changed = CropApi.Editable(await CropApi.PresetsOkAsync(scenario.Admin, scenario.SiteA));
        changed.Add(CropApi.Custom("Article header", 1600, 900));
        await LibraryApi.OkAsync<JsonElement>(await CropApi.SavePresetsAsync(scenario.Admin, scenario.SiteA, 1, changed));

        await RestoreAsync(scenario, archive);

        var presets = await CropApi.PresetsOkAsync(scenario.Admin, scenario.SiteA);
        Assert.Equal(1, presets.GetProperty("revision").GetInt64());
        Assert.Equal(
            saved.GetProperty("presets").EnumerateArray().Select(p => p.ToString()),
            presets.GetProperty("presets").EnumerateArray().Select(p => p.ToString()));
    }

    [Fact]
    public async Task A_restore_of_an_archive_without_presets_goes_back_to_the_defaults()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "transfer-restore-defaults");
        var (_, archive) = await TransferApi.ExportAsync(scenario.App, scenario.Admin, scenario.SiteA);

        var list = CropApi.Editable(await CropApi.PresetsOkAsync(scenario.Admin, scenario.SiteA));
        list.Insert(0, CropApi.Custom("Product", 800, 800, "png"));
        await LibraryApi.OkAsync<JsonElement>(await CropApi.SavePresetsAsync(scenario.Admin, scenario.SiteA, 0, list));

        await RestoreAsync(scenario, archive);

        var presets = await CropApi.PresetsOkAsync(scenario.Admin, scenario.SiteA);
        Assert.Equal(0, presets.GetProperty("revision").GetInt64());
        Assert.Equal(6, presets.GetProperty("presets").GetArrayLength());
    }

    [Fact]
    public async Task An_archive_with_an_invalid_crop_record_is_refused_at_the_check()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "transfer-bad-derivation");
        var original = await LibraryApi.UploadNamedAsync(scenario.Admin, scenario.SiteA, "team.jpg", ImageFixtures.LargePhoto, "image/jpeg");
        await CropImageApiTests.Json(await CropApi.CropAsync(
            scenario.Admin, scenario.SiteA, original.Id, CropApi.Request(1, (0, 0, 4000, 4000), CropApi.Preset("square"), fileName: "square.jpg")));
        var (_, archive) = await TransferApi.ExportAsync(scenario.App, scenario.Admin, scenario.SiteA);

        var bad = ArchiveMutator.EditLines(archive, "parts/media/files.jsonl", row =>
        {
            if (row["derivation"] is JsonObject derivation)
            {
                derivation["area"]!["width"] = 0;
            }

            return row;
        });

        var id = await TransferApi.UploadAsync(scenario.Admin, bad);
        var transfer = await TransferApi.CheckAsync(scenario.App, scenario.Admin, id, "new_site");

        Assert.Equal("refused", transfer.GetProperty("state").GetString());
        Assert.Contains(
            transfer.GetProperty("checkResult").GetProperty("problems").EnumerateArray(),
            p => p.GetProperty("severity").GetString() == "error"
                && p.GetProperty("code").GetString() == "transfer.document_invalid"
                && p.GetProperty("detail").GetString()!.Contains("cropped from", StringComparison.Ordinal));
    }

    private static async Task RestoreAsync(MediaScenario scenario, byte[] archive)
    {
        var id = await TransferApi.UploadAsync(scenario.Admin, archive);
        var check = await TransferApi.CheckAsync(scenario.App, scenario.Admin, id, "restore", scenario.SiteA);
        Assert.True(check.GetProperty("state").GetString() == "awaiting_confirmation", $"The check ended: {check.GetProperty("checkResult")}");
        await PagesApi.OkAsync(
            await TransferApi.ConfirmAsync(scenario.Admin, id, new
            {
                confirmSiteName = "Site A",
                acceptWarnings = true,
                checkFingerprint = check.GetProperty("checkFingerprint").GetString(),
            }),
            System.Net.HttpStatusCode.Accepted);
        await TransferApi.RunWorkerAsync(scenario.App);

        var done = await TransferApi.GetOkAsync(scenario.Admin, id);
        Assert.True(done.GetProperty("state").GetString() == "succeeded", $"The restore ended '{done.GetProperty("state").GetString()}': {done.GetProperty("failureCode")}");
    }
}
