using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;
using QuickBuilder.IntegrationTests.Infrastructure;
using QuickBuilder.Shared.Infrastructure.Data;
using QuickBuilder.Shared.Kernel.Authorization;
using QuickBuilder.TestFixtures.Media;

namespace QuickBuilder.IntegrationTests.Media;

/// <summary>
/// Reading and saving a site's image presets (070 US4; FR-018 to FR-025; contracts/media-api.yaml
/// <c>getImagePresets</c>, <c>saveImagePresets</c>).
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class ImagePresetApiTests(DatabaseFixture database)
{
    private static readonly string[] BuiltInOrder = ["banner", "social", "square", "portrait", "card", "thumbnail"];

    [Fact]
    public async Task A_site_that_never_saved_its_list_gets_the_six_built_ins()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "presets-defaults");

        var list = await CropApi.PresetsOkAsync(scenario.Admin, scenario.SiteA);

        Assert.Equal(0, list.GetProperty("revision").GetInt64());
        Assert.True(list.GetProperty("canManage").GetBoolean());
        var presets = list.GetProperty("presets").EnumerateArray().ToList();
        Assert.Equal(BuiltInOrder, presets.Select(p => p.GetProperty("key").GetString()));
        Assert.All(presets, p => Assert.Equal("builtin", p.GetProperty("kind").GetString()));
        Assert.All(presets, p => Assert.False(p.GetProperty("hidden").GetBoolean()));
        Assert.Equal((1920, 600), (presets[0].GetProperty("width").GetInt32(), presets[0].GetProperty("height").GetInt32()));
        Assert.Equal("jpeg", presets[1].GetProperty("format").GetString());
        Assert.Equal("original", presets[0].GetProperty("format").GetString());
    }

    [Fact]
    public async Task Designers_may_manage_presets_and_editors_may_only_see_them()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "presets-roles");
        var (designer, _) = await scenario.UserAsync((scenario.SiteA, SystemRole.Designer));
        var (editor, _) = await scenario.UserAsync((scenario.SiteA, SystemRole.Editor));

        Assert.True((await CropApi.PresetsOkAsync(designer, scenario.SiteA)).GetProperty("canManage").GetBoolean());
        Assert.False((await CropApi.PresetsOkAsync(editor, scenario.SiteA)).GetProperty("canManage").GetBoolean());
    }

    [Fact]
    public async Task Another_sites_presets_are_not_found()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "presets-other-site");
        var (editor, _) = await scenario.UserAsync((scenario.SiteA, SystemRole.Editor));

        Assert.Equal(HttpStatusCode.NotFound, (await CropApi.PresetsAsync(editor, scenario.SiteB)).StatusCode);
    }

    [Fact]
    public async Task Anonymous_callers_are_refused()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "presets-anonymous");
        using var anonymous = scenario.App.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await CropApi.PresetsAsync(anonymous, scenario.SiteA)).StatusCode);
    }

    [Fact]
    public async Task A_designer_saves_the_order_hidden_built_ins_and_new_presets()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "presets-save");
        var (designer, _) = await scenario.UserAsync((scenario.SiteA, SystemRole.Designer));
        var list = CropApi.Editable(await CropApi.PresetsOkAsync(designer, scenario.SiteA));
        list.Single(p => p!["key"]?.GetValue<string>() == "portrait")!["hidden"] = true;
        list.Insert(0, CropApi.Custom("Product", 800, 800));
        list.Add(CropApi.Custom("Article header", 1600, 900, "webp"));

        var saved = await LibraryApi.OkAsync<JsonElement>(await CropApi.SavePresetsAsync(designer, scenario.SiteA, 0, list));

        Assert.Equal(1, saved.GetProperty("revision").GetInt64());
        var presets = saved.GetProperty("presets").EnumerateArray().ToList();
        Assert.Equal(8, presets.Count);
        Assert.Equal("Product", presets[0].GetProperty("name").GetString());
        Assert.NotEqual(JsonValueKind.Null, presets[0].GetProperty("id").ValueKind);
        Assert.Equal("webp", presets[7].GetProperty("format").GetString());
        Assert.True(Find(saved, "portrait").GetProperty("hidden").GetBoolean());

        var again = await CropApi.PresetsOkAsync(scenario.Admin, scenario.SiteA);
        Assert.Equal(1, again.GetProperty("revision").GetInt64());
        Assert.Equal(presets.Select(p => p.ToString()), again.GetProperty("presets").EnumerateArray().Select(p => p.ToString()));

        // The other site keeps its defaults.
        Assert.Equal(6, (await CropApi.PresetsOkAsync(scenario.Admin, scenario.SiteB)).GetProperty("presets").GetArrayLength());
    }

    [Fact]
    public async Task Editors_may_not_change_presets()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "presets-editor");
        var (editor, _) = await scenario.UserAsync((scenario.SiteA, SystemRole.Editor));
        var list = CropApi.Editable(await CropApi.PresetsOkAsync(editor, scenario.SiteA));

        Assert.Equal(HttpStatusCode.Forbidden, (await CropApi.SavePresetsAsync(editor, scenario.SiteA, 0, list)).StatusCode);
    }

    [Fact]
    public async Task A_stale_revision_is_a_conflict_carrying_the_current_list()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "presets-conflict");
        var list = CropApi.Editable(await CropApi.PresetsOkAsync(scenario.Admin, scenario.SiteA));
        list.Add(CropApi.Custom("First", 500, 500));
        Assert.True((await CropApi.SavePresetsAsync(scenario.Admin, scenario.SiteA, 0, list)).IsSuccessStatusCode);

        var stale = CropApi.Editable(await CropApi.PresetsOkAsync(scenario.Admin, scenario.SiteB));
        var response = await CropApi.SavePresetsAsync(scenario.Admin, scenario.SiteA, 0, stale);

        await LibraryApi.RefusedAsync(response, HttpStatusCode.Conflict, "media.conflict");
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(1, problem.RootElement.GetProperty("current").GetProperty("revision").GetInt64());
        Assert.Contains(problem.RootElement.GetProperty("current").GetProperty("presets").EnumerateArray(), p => p.TryGetProperty("name", out var n) && n.GetString() == "First");
    }

    [Fact]
    public async Task Two_first_saves_at_once_give_one_save_and_one_conflict()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "presets-race");
        var one = CropApi.Editable(await CropApi.PresetsOkAsync(scenario.Admin, scenario.SiteA));
        one.Add(CropApi.Custom("One", 500, 500));
        var two = CropApi.Editable(await CropApi.PresetsOkAsync(scenario.Admin, scenario.SiteA));
        two.Add(CropApi.Custom("Two", 600, 600));

        var responses = await Task.WhenAll(
            CropApi.SavePresetsAsync(scenario.Admin, scenario.SiteA, 0, one),
            CropApi.SavePresetsAsync(scenario.Admin, scenario.SiteA, 0, two));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Built_ins_must_all_be_there_once_and_unchanged()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "presets-builtins");
        var list = CropApi.Editable(await CropApi.PresetsOkAsync(scenario.Admin, scenario.SiteA));
        var missing = new JsonArray([.. list.Where(p => p!["key"]?.GetValue<string>() != "card").Select(p => p!.DeepClone())]);
        var twice = new JsonArray([.. list.Select(p => p!.DeepClone()), new JsonObject { ["kind"] = "builtin", ["key"] = "card", ["hidden"] = true }]);

        await AssertProblems(await CropApi.SavePresetsAsync(scenario.Admin, scenario.SiteA, 0, missing));
        await AssertProblems(await CropApi.SavePresetsAsync(scenario.Admin, scenario.SiteA, 0, twice));
    }

    [Theory]
    [InlineData("square ")]
    [InlineData("SQUARE")]
    [InlineData("Sqúare")]
    public async Task Names_clash_ignoring_case_and_accents(string name)
    {
        using var scenario = await MediaScenario.CreateAsync(database, "presets-names");
        var list = CropApi.Editable(await CropApi.PresetsOkAsync(scenario.Admin, scenario.SiteA));
        list.Add(CropApi.Custom(name, 900, 900));

        var response = await CropApi.SavePresetsAsync(scenario.Admin, scenario.SiteA, 0, list);

        await LibraryApi.RefusedAsync(response, HttpStatusCode.BadRequest, "media.preset_name_taken");
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(6, problem.RootElement.GetProperty("index").GetInt32());
        Assert.Equal(2, problem.RootElement.GetProperty("withIndex").GetInt32());
    }

    [Theory]
    [InlineData(15, 500)]
    [InlineData(500, 8001)]
    public async Task Sizes_out_of_range_are_refused(int width, int height)
    {
        using var scenario = await MediaScenario.CreateAsync(database, "presets-range");
        var list = CropApi.Editable(await CropApi.PresetsOkAsync(scenario.Admin, scenario.SiteA));
        list.Add(CropApi.Custom("Odd", width, height));

        await AssertProblems(await CropApi.SavePresetsAsync(scenario.Admin, scenario.SiteA, 0, list));
    }

    [Fact]
    public async Task A_site_has_at_most_fifty_presets_of_its_own()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "presets-limit");
        var list = CropApi.Editable(await CropApi.PresetsOkAsync(scenario.Admin, scenario.SiteA));
        for (var i = 1; i <= 51; i++)
        {
            list.Add(CropApi.Custom($"Preset {i}", 100 + i, 100));
        }

        await LibraryApi.RefusedAsync(await CropApi.SavePresetsAsync(scenario.Admin, scenario.SiteA, 0, list), HttpStatusCode.BadRequest, "media.preset_limit");
    }

    [Fact]
    public async Task Hiding_a_preset_stops_crops_with_it_and_deleting_one_leaves_its_crops_alone()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "presets-effects");
        var original = await LibraryApi.UploadNamedAsync(scenario.Admin, scenario.SiteA, "team.jpg", ImageFixtures.LargePhoto, "image/jpeg");

        var list = CropApi.Editable(await CropApi.PresetsOkAsync(scenario.Admin, scenario.SiteA));
        list.Add(CropApi.Custom("Product", 800, 800));
        var saved = await LibraryApi.OkAsync<JsonElement>(await CropApi.SavePresetsAsync(scenario.Admin, scenario.SiteA, 0, list));
        var productId = saved.GetProperty("presets").EnumerateArray().Single(p => p.TryGetProperty("name", out var n) && n.GetString() == "Product").GetProperty("id").GetString()!;

        var crop = await CropImageApiTests.Json(await CropApi.CropAsync(scenario.Admin, scenario.SiteA, original.Id, CropApi.Request(1, (0, 0, 4000, 4000), CropApi.Preset(productId))));
        Assert.Equal((800, 800), (crop.GetProperty("width").GetInt32(), crop.GetProperty("height").GetInt32()));
        var cropBytes = await File.ReadAllBytesAsync(scenario.ObjectPath(scenario.SiteA, crop.GetProperty("id").GetGuid()));

        // Hide Square and delete Product.
        var next = CropApi.Editable(saved);
        next.Single(p => p!["key"]?.GetValue<string>() == "square")!["hidden"] = true;
        next.Remove(next.Single(p => p!["name"]?.GetValue<string>() == "Product"));
        Assert.True((await CropApi.SavePresetsAsync(scenario.Admin, scenario.SiteA, 1, next)).IsSuccessStatusCode);

        await LibraryApi.RefusedAsync(
            await CropApi.CropAsync(scenario.Admin, scenario.SiteA, original.Id, CropApi.Request(1, (0, 0, 4000, 4000), CropApi.Preset("square"))),
            HttpStatusCode.BadRequest, "media.preset_not_found");

        var after = await CropImageApiTests.Json(await LibraryApi.GetFileAsync(scenario.Admin, scenario.SiteA, crop.GetProperty("id").GetGuid()));
        Assert.Equal("Product", after.GetProperty("derivation").GetProperty("preset").GetProperty("name").GetString());
        Assert.Equal(cropBytes, await File.ReadAllBytesAsync(scenario.ObjectPath(scenario.SiteA, crop.GetProperty("id").GetGuid())));
    }

    [Fact]
    public async Task A_save_during_an_import_is_refused()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "presets-import");
        var list = CropApi.Editable(await CropApi.PresetsOkAsync(scenario.Admin, scenario.SiteA));

        await using var import = new NpgsqlConnection(scenario.App.ConnectionString);
        await import.OpenAsync();
        await using var transaction = await import.BeginTransactionAsync();
        await SiteWriteLock.EnterExclusiveAsync(import, transaction, scenario.SiteA, CancellationToken.None);

        Assert.Equal((HttpStatusCode)423, (await CropApi.SavePresetsAsync(scenario.Admin, scenario.SiteA, 0, list)).StatusCode);
    }

    private static async Task AssertProblems(HttpResponseMessage response)
    {
        await LibraryApi.RefusedAsync(response, HttpStatusCode.BadRequest, "media.preset_invalid");
    }

    internal static JsonElement Find(JsonElement list, string key) =>
        list.GetProperty("presets").EnumerateArray().Single(p => p.TryGetProperty("key", out var k) && k.GetString() == key);
}
