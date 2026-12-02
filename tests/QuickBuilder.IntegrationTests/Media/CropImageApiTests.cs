using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using NetVips;
using Npgsql;
using QuickBuilder.IntegrationTests.Infrastructure;
using QuickBuilder.Media.Contracts;
using QuickBuilder.Media.Imaging;
using QuickBuilder.Media.Variants;
using QuickBuilder.Shared.Infrastructure.Data;
using QuickBuilder.Shared.Infrastructure.Storage;
using QuickBuilder.Shared.Infrastructure.Storage.Local;
using QuickBuilder.Shared.Kernel.Authorization;
using QuickBuilder.TestFixtures.Media;

namespace QuickBuilder.IntegrationTests.Media;

/// <summary>
/// Cropping an image into a new file (070 US1–US3; FR-001, FR-006 to FR-017; contracts/media-api.yaml
/// <c>cropMediaFile</c>; research IP-01 to IP-08).
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class CropImageApiTests(DatabaseFixture database)
{
    [Fact]
    public async Task A_preset_crop_is_a_new_file_of_exactly_that_size_next_to_the_original()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "crop-preset");
        var folder = await LibraryApi.CreateFolderOkAsync(scenario.Admin, scenario.SiteA, "Shoot");
        var original = await LibraryApi.UploadNamedAsync(scenario.Admin, scenario.SiteA, "team.jpg", ImageFixtures.LargePhoto, "image/jpeg", folder.Id);
        await LibraryApi.SetAltTextAsync(scenario.Admin, scenario.SiteA, original.Id, "Our team");
        var before = await Snapshot(scenario, original.Id);

        var response = await CropApi.CropAsync(scenario.Admin, scenario.SiteA, original.Id,
            CropApi.Request(1, (0, 1250, 6000, 1875), CropApi.Preset("banner"), fileName: "team-banner-hero-1920x600.jpg"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(response.Headers.Location);
        var crop = await Json(response);
        Assert.Equal((1920, 600), (crop.GetProperty("width").GetInt32(), crop.GetProperty("height").GetInt32()));
        Assert.Equal("team-banner-hero-1920x600.jpg", crop.GetProperty("fileName").GetString());
        Assert.Equal(folder.Id, crop.GetProperty("folderId").GetGuid());
        Assert.Equal("Our team", crop.GetProperty("altText").GetString());
        Assert.Equal("image/jpeg", crop.GetProperty("contentType").GetString());
        Assert.False(crop.GetProperty("enlarged").GetBoolean());
        Assert.Equal(JsonValueKind.Null, crop.GetProperty("reducedFrom").ValueKind);
        Assert.False(crop.GetProperty("placedAtTopLevel").GetBoolean());
        Assert.True(crop.GetProperty("canCrop").GetBoolean());

        var derivation = crop.GetProperty("derivation");
        Assert.Equal(original.Id, derivation.GetProperty("source").GetProperty("id").GetGuid());
        Assert.Equal("team.jpg", derivation.GetProperty("source").GetProperty("fileName").GetString());
        Assert.Equal("banner", derivation.GetProperty("preset").GetProperty("key").GetString());
        Assert.Equal(1875, derivation.GetProperty("area").GetProperty("height").GetInt32());
        Assert.Equal((6000, 4000), (derivation.GetProperty("sourceWidth").GetInt32(), derivation.GetProperty("sourceHeight").GetInt32()));

        // SC-004: the original is exactly as it was.
        Assert.Equal(before, await Snapshot(scenario, original.Id));

        // The new file is an ordinary library file, with variants.
        var cropId = crop.GetProperty("id").GetGuid();
        var variant = await scenario.Admin.GetAsync(new Uri($"{LibraryApi.FilePath(scenario.SiteA, cropId)}/variants/640?v=1", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, variant.StatusCode);
        using var image = Image.NewFromBuffer(await (await MediaApi.PublicAsync(scenario.App, MediaScenario.HostA, MediaApi.PublicPath(cropId, "jpg"))).Content.ReadAsByteArrayAsync());
        Assert.Equal((1920, 600), (image.Width, image.Height));
    }

    [Fact]
    public async Task Without_a_name_the_suggested_one_is_used()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "crop-name");
        var original = await LibraryApi.UploadNamedAsync(scenario.Admin, scenario.SiteA, "team.jpg", ImageFixtures.LargePhoto, "image/jpeg");

        var crop = await Json(await CropApi.CropAsync(scenario.Admin, scenario.SiteA, original.Id, CropApi.Request(1, (0, 0, 4000, 4000), CropApi.Preset("square"))));

        Assert.Equal("team-square-1080x1080.jpg", crop.GetProperty("fileName").GetString());
    }

    [Fact]
    public async Task Social_share_defaults_to_jpeg_even_from_a_png()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "crop-social-jpeg");
        var logo = await LibraryApi.UploadNamedAsync(scenario.Admin, scenario.SiteA, "logo.png", ImageFixtures.Logo, "image/png");

        var crop = await Json(await CropApi.CropAsync(scenario.Admin, scenario.SiteA, logo.Id, CropApi.Request(1, (0, 0, 762, 400), CropApi.Preset("social"))));

        Assert.Equal("image/jpeg", crop.GetProperty("contentType").GetString());
        Assert.Equal("logo-social-762x400.jpg", crop.GetProperty("fileName").GetString());
        Assert.Equal("jpeg", crop.GetProperty("derivation").GetProperty("format").GetString());
    }

    [Fact]
    public async Task A_custom_size_and_a_free_crop_come_out_exactly()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "crop-custom-free");
        var original = await LibraryApi.UploadNamedAsync(scenario.Admin, scenario.SiteA, "team.jpg", ImageFixtures.LargePhoto, "image/jpeg");

        var ad = await Json(await CropApi.CropAsync(scenario.Admin, scenario.SiteA, original.Id, CropApi.Request(1, (0, 0, 3640, 450), CropApi.Size(728, 90))));
        Assert.Equal((728, 90), (ad.GetProperty("width").GetInt32(), ad.GetProperty("height").GetInt32()));
        Assert.Equal("team-crop-728x90.jpg", ad.GetProperty("fileName").GetString());
        Assert.Equal(JsonValueKind.Null, ad.GetProperty("derivation").GetProperty("preset").ValueKind);

        var free = await Json(await CropApi.CropAsync(scenario.Admin, scenario.SiteA, original.Id, CropApi.Request(1, (100, 100, 2000, 1500), CropApi.Free(), enlarge: true)));
        Assert.Equal((2000, 1500), (free.GetProperty("width").GetInt32(), free.GetProperty("height").GetInt32()));
        Assert.False(free.GetProperty("enlarged").GetBoolean());
        Assert.Equal(JsonValueKind.Null, free.GetProperty("derivation").GetProperty("target").ValueKind);
    }

    [Theory]
    [InlineData(15, 90)]
    [InlineData(8001, 90)]
    public async Task Custom_sizes_out_of_range_are_refused(int width, int height)
    {
        using var scenario = await MediaScenario.CreateAsync(database, "crop-custom-range");
        var original = await LibraryApi.UploadNamedAsync(scenario.Admin, scenario.SiteA, "team.jpg", ImageFixtures.LargePhoto, "image/jpeg");

        await AssertField(await CropApi.CropAsync(scenario.Admin, scenario.SiteA, original.Id, CropApi.Request(1, (0, 0, 6000, 4000), CropApi.Size(width, height))), "target");
    }

    [Fact]
    public async Task A_result_over_the_pixel_limit_is_refused()
    {
        using var scenario = await MediaScenario.CreateAsync(
            database, "crop-pixel-limit", settings: new Dictionary<string, string> { ["Media:MaxImagePixels"] = "30000000" });
        var original = await LibraryApi.UploadNamedAsync(scenario.Admin, scenario.SiteA, "team.jpg", ImageFixtures.LargePhoto, "image/jpeg");

        await AssertField(await CropApi.CropAsync(scenario.Admin, scenario.SiteA, original.Id, CropApi.Request(1, (0, 0, 6000, 4000), CropApi.Size(7500, 5000), enlarge: true)), "target");
    }

    [Fact]
    public async Task Formats_convert_and_jpeg_flattens_transparency_onto_white()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "crop-formats");
        var photo = await LibraryApi.UploadNamedAsync(scenario.Admin, scenario.SiteA, "team.jpg", ImageFixtures.LargePhoto, "image/jpeg");
        var logo = await LibraryApi.UploadNamedAsync(scenario.Admin, scenario.SiteA, "logo.png", ImageFixtures.Logo, "image/png");

        var png = await Json(await CropApi.CropAsync(scenario.Admin, scenario.SiteA, photo.Id, CropApi.Request(1, (0, 0, 4000, 4000), CropApi.Preset("thumbnail"), format: "png", fileName: "thumb.jpg")));
        Assert.Equal("image/png", png.GetProperty("contentType").GetString());
        Assert.Equal("thumb.png", png.GetProperty("fileName").GetString());

        var flat = await Json(await CropApi.CropAsync(scenario.Admin, scenario.SiteA, logo.Id, CropApi.Request(1, (0, 0, 400, 400), CropApi.Preset("thumbnail"), format: "jpeg")));
        Assert.Equal("image/jpeg", flat.GetProperty("contentType").GetString());
        using var image = Image.NewFromBuffer(await File.ReadAllBytesAsync(scenario.ObjectPath(scenario.SiteA, flat.GetProperty("id").GetGuid())));
        Assert.False(image.HasAlpha());
        using var corner = image.ExtractArea(0, 0, 4, 4);
        Assert.True(corner.Min() > 230, $"Corner minimum {corner.Min()}: transparency was not flattened onto white.");

        var webp = await Json(await CropApi.CropAsync(scenario.Admin, scenario.SiteA, logo.Id, CropApi.Request(1, (0, 0, 400, 400), CropApi.Preset("thumbnail"), format: "webp")));
        Assert.Equal("image/webp", webp.GetProperty("contentType").GetString());

        await AssertField(await CropApi.CropAsync(scenario.Admin, scenario.SiteA, logo.Id, CropApi.Request(1, (0, 0, 400, 400), CropApi.Preset("thumbnail"), format: "gif")), "format");
    }

    [Fact]
    public async Task A_too_small_area_is_not_enlarged_unless_asked()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "crop-small");
        var logo = await LibraryApi.UploadNamedAsync(scenario.Admin, scenario.SiteA, "logo.png", ImageFixtures.Logo, "image/png");

        var reduced = await Json(await CropApi.CropAsync(scenario.Admin, scenario.SiteA, logo.Id, CropApi.Request(1, (0, 0, 400, 400), CropApi.Preset("square"))));
        Assert.Equal((400, 400), (reduced.GetProperty("width").GetInt32(), reduced.GetProperty("height").GetInt32()));
        Assert.Equal(1080, reduced.GetProperty("reducedFrom").GetProperty("width").GetInt32());

        var enlarged = await Json(await CropApi.CropAsync(scenario.Admin, scenario.SiteA, logo.Id, CropApi.Request(1, (0, 0, 400, 400), CropApi.Preset("square"), enlarge: true)));
        Assert.Equal((1080, 1080), (enlarged.GetProperty("width").GetInt32(), enlarged.GetProperty("height").GetInt32()));
        Assert.True(enlarged.GetProperty("enlarged").GetBoolean());
    }

    [Fact]
    public async Task Retrying_an_attempt_answers_with_the_same_file()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "crop-retry");
        var original = await LibraryApi.UploadNamedAsync(scenario.Admin, scenario.SiteA, "team.jpg", ImageFixtures.LargePhoto, "image/jpeg");
        var body = CropApi.Request(1, (0, 1250, 6000, 1875), CropApi.Preset("banner"), attemptId: Guid.NewGuid());

        var first = await CropApi.CropAsync(scenario.Admin, scenario.SiteA, original.Id, body);
        var again = await CropApi.CropAsync(scenario.Admin, scenario.SiteA, original.Id, body);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal((await Json(first)).GetProperty("id").GetGuid(), (await Json(again)).GetProperty("id").GetGuid());
        Assert.Equal(2, (await scenario.RowsAsync()).Count);
    }

    [Fact]
    public async Task Concurrent_requests_of_one_attempt_make_one_file_and_leave_no_bytes_behind()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "crop-concurrent");
        var original = await LibraryApi.UploadNamedAsync(scenario.Admin, scenario.SiteA, "team.jpg", ImageFixtures.LargePhoto, "image/jpeg");
        var body = CropApi.Request(1, (0, 0, 4000, 4000), CropApi.Preset("thumbnail"), attemptId: Guid.NewGuid());

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => CropApi.CropAsync(scenario.Admin, scenario.SiteA, original.Id, body)));

        Assert.All(responses, r => Assert.True(r.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK, r.StatusCode.ToString()));
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        var ids = await Task.WhenAll(responses.Select(async r => (await Json(r)).GetProperty("id").GetGuid()));
        Assert.Single(ids.Distinct());

        var rows = await scenario.RowsAsync();
        Assert.Equal(2, rows.Count);
        var originals = scenario.StoredObjects().Where(p => p.Contains($"{Path.DirectorySeparatorChar}media{Path.DirectorySeparatorChar}", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, originals.Count);
    }

    [Fact]
    public async Task A_crop_of_a_changed_or_missing_original_is_refused()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "crop-stale");
        var original = await LibraryApi.UploadNamedAsync(scenario.Admin, scenario.SiteA, "team.jpg", ImageFixtures.LargePhoto, "image/jpeg");

        await LibraryApi.RefusedAsync(
            await CropApi.CropAsync(scenario.Admin, scenario.SiteA, original.Id, CropApi.Request(2, (0, 0, 4000, 4000), CropApi.Preset("square"))),
            HttpStatusCode.Conflict, "media.conflict");

        await LibraryApi.RefusedAsync(
            await CropApi.CropAsync(scenario.Admin, scenario.SiteB, original.Id, CropApi.Request(1, (0, 0, 4000, 4000), CropApi.Preset("square"))),
            HttpStatusCode.NotFound, "media.not_found");

        Assert.True((await MediaApi.DeleteAsync(scenario.Admin, scenario.SiteA, original.Id)).IsSuccessStatusCode);
        await LibraryApi.RefusedAsync(
            await CropApi.CropAsync(scenario.Admin, scenario.SiteA, original.Id, CropApi.Request(1, (0, 0, 4000, 4000), CropApi.Preset("square"))),
            HttpStatusCode.NotFound, "media.not_found");

        // The original is in the trash, which hides it from every read but the trash's own; no crop was made.
        Assert.Empty(await scenario.RowsAsync());
    }

    [Theory]
    [InlineData("anim.gif", "image/gif")]
    [InlineData("anim.webp", "image/webp")]
    [InlineData("brochure.pdf", "application/pdf")]
    public async Task Animated_images_and_documents_cannot_be_cropped(string name, string type)
    {
        using var scenario = await MediaScenario.CreateAsync(database, "crop-unsupported");
        var bytes = type switch
        {
            "image/gif" => ImageFixtures.AnimatedGif,
            "image/webp" => ImageFixtures.AnimatedWebp,
            _ => SampleFiles.Pdf,
        };
        var file = await LibraryApi.UploadNamedAsync(scenario.Admin, scenario.SiteA, name, bytes, type);
        Assert.False(file.CanCrop);

        await LibraryApi.RefusedAsync(
            await CropApi.CropAsync(scenario.Admin, scenario.SiteA, file.Id, CropApi.Request(1, (0, 0, 100, 100), CropApi.Free())),
            HttpStatusCode.BadRequest, "media.crop_unsupported");
    }

    [Fact]
    public async Task Missing_bytes_are_refused_and_nothing_is_created()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "crop-missing-bytes");
        var original = await LibraryApi.UploadNamedAsync(scenario.Admin, scenario.SiteA, "team.jpg", ImageFixtures.LargePhoto, "image/jpeg");
        File.Delete(scenario.ObjectPath(scenario.SiteA, original.Id));

        await LibraryApi.RefusedAsync(
            await CropApi.CropAsync(scenario.Admin, scenario.SiteA, original.Id, CropApi.Request(1, (0, 0, 4000, 4000), CropApi.Preset("square"))),
            HttpStatusCode.BadRequest, "media.crop_unsupported");
        Assert.Single(await scenario.RowsAsync());
    }

    [Fact]
    public async Task Bad_areas_and_unknown_presets_are_refused_with_the_field()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "crop-invalid");
        var original = await LibraryApi.UploadNamedAsync(scenario.Admin, scenario.SiteA, "team.jpg", ImageFixtures.LargePhoto, "image/jpeg");

        await AssertField(await CropApi.CropAsync(scenario.Admin, scenario.SiteA, original.Id, CropApi.Request(1, (100, 0, 6000, 1875), CropApi.Preset("banner"))), "area");
        await AssertField(await CropApi.CropAsync(scenario.Admin, scenario.SiteA, original.Id, CropApi.Request(1, (0, 0, 6000, 4000), CropApi.Preset("banner"))), "area");
        await AssertField(await CropApi.CropAsync(scenario.Admin, scenario.SiteA, original.Id, CropApi.Request(1, (0, 0, 6000, 4000), CropApi.Size(15, 10))), "target");

        await LibraryApi.RefusedAsync(
            await CropApi.CropAsync(scenario.Admin, scenario.SiteA, original.Id, CropApi.Request(1, (0, 0, 6000, 4000), CropApi.Preset("nonsense"))),
            HttpStatusCode.BadRequest, "media.preset_not_found");

        Assert.Single(await scenario.RowsAsync());
    }

    [Fact]
    public async Task Cropping_needs_the_upload_capability()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "crop-rights");
        var original = await LibraryApi.UploadNamedAsync(scenario.Admin, scenario.SiteA, "team.jpg", ImageFixtures.LargePhoto, "image/jpeg");
        var (editor, _) = await scenario.UserAsync((scenario.SiteA, SystemRole.Editor));
        var (stranger, _) = await scenario.UserAsync((scenario.SiteB, SystemRole.Editor));

        var allowed = await CropApi.CropAsync(editor, scenario.SiteA, original.Id, CropApi.Request(1, (0, 0, 4000, 4000), CropApi.Preset("square")));
        Assert.Equal(HttpStatusCode.Created, allowed.StatusCode);

        var refused = await CropApi.CropAsync(stranger, scenario.SiteA, original.Id, CropApi.Request(1, (0, 0, 4000, 4000), CropApi.Preset("square")));
        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
    }

    [Fact]
    public async Task A_full_storage_creates_nothing()
    {
        using var scenario = await MediaScenario.CreateAsync(
            database, "crop-storage-full",
            services => services.AddSingleton<IFileStorage>(sp => new FaultyStorage(sp.GetRequiredService<LocalFileStorage>())));
        var original = await LibraryApi.UploadNamedAsync(scenario.Admin, scenario.SiteA, "team.jpg", ImageFixtures.LargePhoto, "image/jpeg");
        ((FaultyStorage)scenario.App.Services.GetRequiredService<IFileStorage>()).FailWrite = (0, FaultyStorage.DiskFull());

        await LibraryApi.RefusedAsync(
            await CropApi.CropAsync(scenario.Admin, scenario.SiteA, original.Id, CropApi.Request(1, (0, 0, 4000, 4000), CropApi.Preset("square"))),
            HttpStatusCode.InsufficientStorage, "media.storage_full");
        Assert.Single(await scenario.RowsAsync());
    }

    [Fact]
    public async Task A_crop_during_an_import_is_refused_and_leaves_nothing()
    {
        using var scenario = await MediaScenario.CreateAsync(database, "crop-import");
        var original = await LibraryApi.UploadNamedAsync(scenario.Admin, scenario.SiteA, "team.jpg", ImageFixtures.LargePhoto, "image/jpeg");

        await using var import = new NpgsqlConnection(scenario.App.ConnectionString);
        await import.OpenAsync();
        await using var transaction = await import.BeginTransactionAsync();
        await SiteWriteLock.EnterExclusiveAsync(import, transaction, scenario.SiteA, CancellationToken.None);

        var response = await CropApi.CropAsync(scenario.Admin, scenario.SiteA, original.Id, CropApi.Request(1, (0, 0, 4000, 4000), CropApi.Preset("square")));
        Assert.Equal((HttpStatusCode)423, response.StatusCode);

        await transaction.RollbackAsync();
        Assert.Single(await scenario.RowsAsync());
        Assert.Single(scenario.StoredObjects(), p => p.Contains($"{Path.DirectorySeparatorChar}media{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
    }

    [Fact]
    public async Task No_free_imaging_slot_in_time_is_busy_with_a_retry_hint()
    {
        using var scenario = await MediaScenario.CreateAsync(
            database, "crop-busy",
            settings: new Dictionary<string, string> { ["Media:Variants:MaxConcurrent"] = "1", ["Media:Variants:Timeout"] = "00:00:01" });
        var original = await LibraryApi.UploadNamedAsync(scenario.Admin, scenario.SiteA, "team.jpg", ImageFixtures.LargePhoto, "image/jpeg");
        var slots = scenario.App.Services.GetRequiredService<ImagingSlots>();
        await slots.WaitAsync(CancellationToken.None);

        try
        {
            var response = await CropApi.CropAsync(scenario.Admin, scenario.SiteA, original.Id, CropApi.Request(1, (0, 0, 4000, 4000), CropApi.Preset("square")));
            await LibraryApi.RefusedAsync(response, HttpStatusCode.ServiceUnavailable, "media.busy");
            Assert.NotNull(response.Headers.RetryAfter);
        }
        finally
        {
            slots.Release();
        }
    }

    [Fact]
    public async Task An_encoding_that_runs_out_of_time_creates_nothing()
    {
        using var scenario = await MediaScenario.CreateAsync(
            database, "crop-timeout",
            services => services.AddSingleton<ICropEncoder, StuckEncoder>(),
            settings: new Dictionary<string, string> { ["Media:Variants:Timeout"] = "00:00:01" });
        var original = await LibraryApi.UploadNamedAsync(scenario.Admin, scenario.SiteA, "team.jpg", ImageFixtures.LargePhoto, "image/jpeg");
        var before = scenario.StoredObjects().Count;

        await LibraryApi.RefusedAsync(
            await CropApi.CropAsync(scenario.Admin, scenario.SiteA, original.Id, CropApi.Request(1, (0, 0, 4000, 4000), CropApi.Preset("square"))),
            HttpStatusCode.BadRequest, "media.crop_failed");

        Assert.Single(await scenario.RowsAsync());
        Assert.Equal(before, scenario.StoredObjects().Count);
    }

    [Fact]
    public async Task When_the_folder_is_gone_the_crop_lands_at_the_top_level()
    {
        using var scenario = await MediaScenario.CreateAsync(
            database, "crop-folder-gone",
            services => services.AddSingleton<IFileStorage>(sp => new HookedStorage(sp.GetRequiredService<LocalFileStorage>())));
        var folder = await LibraryApi.CreateFolderOkAsync(scenario.Admin, scenario.SiteA, "Shoot");
        var original = await LibraryApi.UploadNamedAsync(scenario.Admin, scenario.SiteA, "team.jpg", ImageFixtures.LargePhoto, "image/jpeg", folder.Id);

        // After the handler has read the original's folder, and while the crop's bytes are being
        // stored, another member moves the original out and deletes the folder.
        var storage = (HookedStorage)scenario.App.Services.GetRequiredService<IFileStorage>();
        storage.BeforeNextWrite = async () =>
        {
            await LibraryApi.MoveAsync(scenario.Admin, scenario.SiteA, [original.Id], null);
            Assert.Equal(HttpStatusCode.NoContent, (await LibraryApi.DeleteFolderAsync(scenario.Admin, scenario.SiteA, folder.Id)).StatusCode);
        };

        var crop = await Json(await CropApi.CropAsync(scenario.Admin, scenario.SiteA, original.Id, CropApi.Request(1, (0, 0, 4000, 4000), CropApi.Preset("square"))));

        Assert.True(crop.GetProperty("placedAtTopLevel").GetBoolean());
        Assert.Equal(JsonValueKind.Null, crop.GetProperty("folderId").ValueKind);
    }

    private static async Task AssertField(HttpResponseMessage response, string field)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, body);
        using var problem = JsonDocument.Parse(body);
        Assert.Equal("media.invalid_crop", problem.RootElement.GetProperty("errorCode").GetString());
        Assert.Equal(field, problem.RootElement.GetProperty("field").GetString());
    }

    internal static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {body}");
        using var document = JsonDocument.Parse(body);
        return document.RootElement.Clone();
    }

    private static async Task<(string Hash, string PublicPath, int? Width, int? Height, string? AltText, int Places)> Snapshot(MediaScenario scenario, Guid fileId)
    {
        var file = await LibraryApi.OkAsync<MediaFileDto>(await LibraryApi.GetFileAsync(scenario.Admin, scenario.SiteA, fileId));
        var bytes = await File.ReadAllBytesAsync(scenario.ObjectPath(scenario.SiteA, fileId));
        return (Convert.ToHexString(SHA256.HashData(bytes)), file.PublicPath, file.Width, file.Height, file.AltText, file.Usage.Places);
    }

    /// <summary>An encoder that never finishes on its own: stops only when cancelled.</summary>
    private sealed class StuckEncoder : ICropEncoder
    {
        public async Task<byte[]> EncodeAsync(Stream original, CropJob job, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return [];
        }
    }

    /// <summary>Local storage that runs a hook once, before the next write.</summary>
    private sealed class HookedStorage(IFileStorage inner) : IFileStorage
    {
        public Func<Task>? BeforeNextWrite { get; set; }

        public async Task WriteAsync(StorageKey key, Stream content, CancellationToken cancellationToken = default)
        {
            if (BeforeNextWrite is { } hook)
            {
                BeforeNextWrite = null;
                await hook();
            }

            await inner.WriteAsync(key, content, cancellationToken);
        }

        public Task<StoredFile?> OpenReadAsync(StorageKey key, CancellationToken cancellationToken = default) => inner.OpenReadAsync(key, cancellationToken);

        public Task<bool> ExistsAsync(StorageKey key, CancellationToken cancellationToken = default) => inner.ExistsAsync(key, cancellationToken);

        public Task DeleteAsync(StorageKey key, CancellationToken cancellationToken = default) => inner.DeleteAsync(key, cancellationToken);

        public IAsyncEnumerable<StoredFileInfo> ListAsync(string prefix, CancellationToken cancellationToken = default) => inner.ListAsync(prefix, cancellationToken);
    }
}
