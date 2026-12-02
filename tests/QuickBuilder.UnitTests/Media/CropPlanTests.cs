using System.Text.Json;
using QuickBuilder.Media.Domain;

namespace QuickBuilder.UnitTests.Media;

/// <summary>
/// Crop geometry: the area's bounds, the ratio tolerance, the result size and the no-enlargement
/// rule (070 research IP-02, IP-03). Every case comes from tests/fixtures/media/crop-vectors.json,
/// which the admin's cropGeometry.spec.ts reads too, so both sides agree (IP-13).
/// </summary>
public sealed class CropPlanTests
{
    private const long DefaultMaxPixels = 100_000_000;

    public static TheoryData<string> Cases()
    {
        var data = new TheoryData<string>();
        foreach (var item in Vectors().EnumerateArray())
        {
            data.Add(item.GetProperty("name").GetString()!);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_shared_case_resolves_as_expected(string name)
    {
        var item = Vectors().EnumerateArray().Single(c => c.GetProperty("name").GetString() == name);

        var image = item.GetProperty("image");
        var a = item.GetProperty("area");
        var area = new CropArea(a[0].GetInt32(), a[1].GetInt32(), a[2].GetInt32(), a[3].GetInt32());
        var t = item.GetProperty("target");
        CropTarget target = t.TryGetProperty("free", out _)
            ? CropTarget.Free
            : new CropTarget.Fixed(t.GetProperty("width").GetInt32(), t.GetProperty("height").GetInt32());
        var maxPixels = item.TryGetProperty("maxPixels", out var mp) ? mp.GetInt64() : DefaultMaxPixels;

        var decision = CropPlan.Resolve(image[0].GetInt32(), image[1].GetInt32(), area, target, item.GetProperty("enlarge").GetBoolean(), maxPixels);

        var expect = item.GetProperty("expect");
        if (expect.TryGetProperty("valid", out var valid) && !valid.GetBoolean())
        {
            Assert.False(decision.IsValid, $"{name}: expected a refusal");
            Assert.Equal(expect.GetProperty("field").GetString(), decision.Field);
            return;
        }

        Assert.True(decision.IsValid, $"{name}: {decision.Detail}");
        var size = decision.Size!;
        Assert.Equal(expect.GetProperty("width").GetInt32(), size.Width);
        Assert.Equal(expect.GetProperty("height").GetInt32(), size.Height);
        Assert.Equal(expect.GetProperty("enlarged").GetBoolean(), size.Enlarged);

        var reduced = expect.GetProperty("reducedFrom");
        if (reduced.ValueKind == JsonValueKind.Null)
        {
            Assert.Null(size.ReducedFrom);
        }
        else
        {
            Assert.Equal((reduced[0].GetInt32(), reduced[1].GetInt32()), size.ReducedFrom);
        }
    }

    [Theory]
    [InlineData(4000, 1250, 1920, 600, 2)]
    [InlineData(6000, 4000, 1080, 720, 4)]
    [InlineData(6000, 4000, 400, 266, 8)]
    [InlineData(4000, 4000, 1080, 1080, 2)]
    [InlineData(2000, 1500, 2000, 1500, 1)]
    [InlineData(1920, 600, 1920, 600, 1)]
    [InlineData(3000, 2000, 1600, 1000, 1)]
    public void Jpeg_shrink_on_load_is_the_largest_factor_the_result_allows(int areaW, int areaH, int resultW, int resultH, int expected) =>
        Assert.Equal(expected, CropPlan.ShrinkFor(new CropArea(0, 0, areaW, areaH), resultW, resultH));

    [Fact]
    public void Scaling_an_area_by_the_shrink_factor_keeps_it_inside_the_shrunk_image()
    {
        var scaled = CropPlan.Scale(new CropArea(3, 5, 4001, 1251), 2, shrunkWidth: 3000, shrunkHeight: 1500);

        Assert.Equal(new CropArea(1, 2, 2000, 625), scaled);
        Assert.True(scaled.X + scaled.Width <= 3000);
        Assert.True(scaled.Y + scaled.Height <= 1500);
    }

    private static JsonElement Vectors()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "crop-vectors.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.GetProperty("cases").Clone();
    }
}
