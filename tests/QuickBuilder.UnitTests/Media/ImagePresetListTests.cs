using QuickBuilder.Media.Domain;

namespace QuickBuilder.UnitTests.Media;

/// <summary>A site's preset list: defaults, normalising, validation (070 FR-018 to FR-022, data-model.md §2).</summary>
public sealed class ImagePresetListTests
{
    private const long MaxPixels = 100_000_000;

    private static readonly string[] BuiltInOrder = ["banner", "social", "square", "portrait", "card", "thumbnail"];

    [Fact]
    public void The_defaults_are_the_six_built_ins_in_order_with_their_sizes_and_formats()
    {
        var presets = ImagePresetList.Defaults.Resolve();

        Assert.Equal(BuiltInOrder, presets.Select(p => p.Key));
        Assert.All(presets, p => Assert.False(p.Hidden));
        Assert.Equal((1920, 600), (presets[0].Width, presets[0].Height));
        Assert.Equal((1200, 630), (presets[1].Width, presets[1].Height));
        Assert.Equal((1080, 1080), (presets[2].Width, presets[2].Height));
        Assert.Equal((1080, 1920), (presets[3].Width, presets[3].Height));
        Assert.Equal((800, 600), (presets[4].Width, presets[4].Height));
        Assert.Equal((400, 400), (presets[5].Width, presets[5].Height));
        Assert.Equal(OutputFormat.Jpeg, presets[1].Format);
        Assert.All(presets.Where(p => p.Key != "social"), p => Assert.Equal(OutputFormat.Original, p.Format));
    }

    [Fact]
    public void Reading_appends_missing_built_ins_and_drops_unknown_ones()
    {
        var stored = """
            [{"kind":"custom","id":"0193a000-0000-7000-8000-000000000001","name":"Product","width":800,"height":800,"format":"original"},
             {"kind":"builtin","key":"square","hidden":true},
             {"kind":"builtin","key":"retired","hidden":false}]
            """;

        var list = ImagePresetList.FromJson(stored);
        var presets = list.Resolve();

        Assert.Equal("Product", presets[0].Name);
        Assert.Equal("square", presets[1].Key);
        Assert.True(presets[1].Hidden);
        Assert.Equal(["banner", "social", "portrait", "card", "thumbnail"], presets.Skip(2).Select(p => p.Key));
        Assert.DoesNotContain(presets, p => p.Key == "retired");
    }

    [Fact]
    public void A_valid_list_saves_with_ids_for_new_presets()
    {
        var entries = Defaults().Prepend(new PresetEntry.Custom(null, "  Article header ", 1600, 900, OutputFormat.Webp)).ToList();

        var result = ImagePresetList.Validate(entries, MaxPixels);

        Assert.True(result.IsValid);
        var custom = Assert.IsType<PresetEntry.Custom>(result.List!.Entries[0]);
        Assert.NotNull(custom.Id);
        Assert.Equal("Article header", custom.Name);
    }

    [Fact]
    public void Every_built_in_must_appear_exactly_once()
    {
        var missing = Defaults().Where(e => e is not PresetEntry.BuiltIn { Key: "card" }).ToList();
        var twice = Defaults().Append(new PresetEntry.BuiltIn("card", true)).ToList();
        var unknown = Defaults().Append(new PresetEntry.BuiltIn("retired", false)).ToList();

        Assert.Equal("media.preset_invalid", ImagePresetList.Validate(missing, MaxPixels).Error!.Code);
        Assert.Equal("media.preset_invalid", ImagePresetList.Validate(twice, MaxPixels).Error!.Code);
        Assert.Equal("media.preset_invalid", ImagePresetList.Validate(unknown, MaxPixels).Error!.Code);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\u0007")]
    public void A_name_must_have_text(string name)
    {
        var result = ImagePresetList.Validate([.. Defaults(), new PresetEntry.Custom(null, name, 800, 800, OutputFormat.Original)], MaxPixels);

        Assert.Equal("media.preset_invalid", result.Error!.Code);
        Assert.Contains(result.Problems, p => p.Index == 6 && p.Field == "name");
    }

    [Fact]
    public void A_name_is_at_most_sixty_characters()
    {
        var ok = ImagePresetList.Validate([.. Defaults(), new PresetEntry.Custom(null, new string('a', 60), 800, 800, OutputFormat.Original)], MaxPixels);
        var tooLong = ImagePresetList.Validate([.. Defaults(), new PresetEntry.Custom(null, new string('a', 61), 800, 800, OutputFormat.Original)], MaxPixels);

        Assert.True(ok.IsValid);
        Assert.Equal("media.preset_invalid", tooLong.Error!.Code);
    }

    [Theory]
    [InlineData("square ")]
    [InlineData("SQUARE")]
    [InlineData("Sqúare")]
    public void Names_are_unique_ignoring_case_and_accents_against_built_ins(string name)
    {
        var result = ImagePresetList.Validate([.. Defaults(), new PresetEntry.Custom(null, name, 900, 900, OutputFormat.Original)], MaxPixels);

        Assert.Equal("media.preset_name_taken", result.Error!.Code);
        Assert.Equal(6, result.Index);
        Assert.Equal(2, result.WithIndex);
    }

    [Fact]
    public void Names_are_unique_among_custom_presets()
    {
        var result = ImagePresetList.Validate(
            [.. Defaults(), new PresetEntry.Custom(null, "Product", 800, 800, OutputFormat.Original), new PresetEntry.Custom(null, "product", 600, 600, OutputFormat.Original)],
            MaxPixels);

        Assert.Equal("media.preset_name_taken", result.Error!.Code);
        Assert.Equal(7, result.Index);
        Assert.Equal(6, result.WithIndex);
    }

    [Theory]
    [InlineData(15, 800)]
    [InlineData(800, 15)]
    [InlineData(8001, 800)]
    [InlineData(800, 8001)]
    public void Sizes_are_sixteen_to_eight_thousand(int width, int height)
    {
        var result = ImagePresetList.Validate([.. Defaults(), new PresetEntry.Custom(null, "Odd", width, height, OutputFormat.Original)], MaxPixels);

        Assert.Equal("media.preset_invalid", result.Error!.Code);
        Assert.Contains(result.Problems, p => p.Index == 6 && p.Field is "width" or "height");
    }

    [Fact]
    public void A_size_over_the_pixel_limit_is_refused()
    {
        var result = ImagePresetList.Validate([.. Defaults(), new PresetEntry.Custom(null, "Huge", 8000, 8000, OutputFormat.Original)], 10_000_000);

        Assert.Equal("media.preset_invalid", result.Error!.Code);
    }

    [Fact]
    public void A_site_has_at_most_fifty_presets_of_its_own()
    {
        var fifty = Enumerable.Range(1, 50).Select(i => (PresetEntry)new PresetEntry.Custom(null, $"Preset {i}", 100 + i, 100, OutputFormat.Original));
        var fiftyOne = fifty.Append(new PresetEntry.Custom(null, "One more", 999, 100, OutputFormat.Original));

        Assert.True(ImagePresetList.Validate([.. Defaults(), .. fifty], MaxPixels).IsValid);
        Assert.Equal("media.preset_limit", ImagePresetList.Validate([.. Defaults(), .. fiftyOne], MaxPixels).Error!.Code);
    }

    [Fact]
    public void Custom_ids_are_unique()
    {
        var id = Guid.CreateVersion7();
        var result = ImagePresetList.Validate(
            [.. Defaults(), new PresetEntry.Custom(id, "One", 800, 800, OutputFormat.Original), new PresetEntry.Custom(id, "Two", 600, 600, OutputFormat.Original)],
            MaxPixels);

        Assert.Equal("media.preset_invalid", result.Error!.Code);
    }

    [Fact]
    public void Find_skips_hidden_presets_and_resolves_custom_ids()
    {
        var id = Guid.CreateVersion7();
        var entries = Defaults()
            .Select(e => e is PresetEntry.BuiltIn { Key: "portrait" } ? new PresetEntry.BuiltIn("portrait", true) : e)
            .Append(new PresetEntry.Custom(id, "Product", 800, 800, OutputFormat.Png))
            .ToList();
        var list = ImagePresetList.Validate(entries, MaxPixels).List!;

        Assert.Equal((1920, 600), (list.Find("banner")!.Width, list.Find("banner")!.Height));
        Assert.Null(list.Find("portrait"));
        Assert.Null(list.Find("nonsense"));
        Assert.Equal(OutputFormat.Png, list.Find(id.ToString())!.Format);
    }

    [Fact]
    public void Json_round_trips()
    {
        var id = Guid.CreateVersion7();
        var list = ImagePresetList.Validate([new PresetEntry.Custom(id, "Product", 800, 800, OutputFormat.Webp), .. Defaults()], MaxPixels).List!;

        var again = ImagePresetList.FromJson(list.ToJson());

        Assert.Equal(list.Resolve(), again.Resolve());
    }

    private static List<PresetEntry> Defaults() => [.. BuiltInOrder.Select(k => (PresetEntry)new PresetEntry.BuiltIn(k, false))];
}
