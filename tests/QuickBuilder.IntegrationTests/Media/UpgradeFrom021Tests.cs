using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using QuickBuilder.IntegrationTests.Infrastructure;
using QuickBuilder.Media.Domain;
using QuickBuilder.Media.Infrastructure;
using QuickBuilder.Shared.Infrastructure.MultiSite;
using QuickBuilder.TestFixtures.Media;

namespace QuickBuilder.IntegrationTests.Media;

/// <summary>
/// Upgrading from 021's Media schema keeps every file as it was, and every site gets the
/// built-in presets without any data being written (070 FR-019, FR-027; constitution
/// Principle III).
/// </summary>
/// <remarks>
/// The earlier installation is built by the application itself, then the Media schema is
/// migrated back to 021's last migration, which removes the two 070 tables. Starting the current
/// application against that database is the upgrade.
/// </remarks>
[Collection(DatabaseCollection.Name)]
public sealed class UpgradeFrom021Tests(DatabaseFixture database) : IAsyncLifetime
{
    private const string MediaAt021 = "20261106012910_AddFileTrash";
    private const string Host = "upgrade-021.test";

    private readonly string _storage = QuickBuilderApp.CreateTemporaryStorage();

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        QuickBuilderApp.TryDeleteDirectory(_storage);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Files_are_unchanged_and_every_site_has_the_default_presets()
    {
        var connection = await database.CreateDatabaseAsync("upgrade-021");

        Guid siteId;
        List<MediaFile> before;
        using (var earlier = new QuickBuilderApp(connection, storagePath: _storage))
        {
            var admin = await earlier.CreateAdminClientAsync();
            siteId = await MediaApi.CreateSiteAsync(admin, "Upgraded", Host);
            await LibraryApi.UploadNamedAsync(admin, siteId, "photo.jpg", ImageFixtures.RotatedPhoto, "image/jpeg");
            await LibraryApi.UploadNamedAsync(admin, siteId, "logo.png", ImageFixtures.Logo, "image/png");
            before = await RowsAsync(earlier);
        }

        await using (var media = new MediaDbContext(
            new DbContextOptionsBuilder<MediaDbContext>()
                .UseNpgsql(connection, n => n.MigrationsHistoryTable("__EFMigrationsHistory", MediaDbContext.Schema))
                .Options,
            NoSite.Instance))
        {
            await media.GetService<IMigrator>().MigrateAsync(MediaAt021);
        }

        using var app = new QuickBuilderApp(connection, storagePath: _storage);
        using var upgraded = await app.CreateAdminClientAsync();

        Assert.Equal(1, await CountAsync(app, "SELECT count(*) FROM media.\"__EFMigrationsHistory\" WHERE \"MigrationId\" LIKE '%_AddImagePresetsAndDerivations'"));
        Assert.Equal(0, await CountAsync(app, "SELECT count(*) FROM media.image_preset_lists"));
        Assert.Equal(0, await CountAsync(app, "SELECT count(*) FROM media.file_derivations"));

        var after = await RowsAsync(app);
        Assert.Equal(
            before.Select(f => (f.Id, f.StorageKey, f.SizeBytes, f.ContentVersion, f.Width, f.Height, f.AltText, f.FolderId)).OrderBy(r => r.Id),
            after.Select(f => (f.Id, f.StorageKey, f.SizeBytes, f.ContentVersion, f.Width, f.Height, f.AltText, f.FolderId)).OrderBy(r => r.Id));

        var presets = await CropApi.PresetsOkAsync(upgraded, siteId);
        Assert.Equal(0, presets.GetProperty("revision").GetInt64());
        Assert.Equal(
            ["banner", "social", "square", "portrait", "card", "thumbnail"],
            presets.GetProperty("presets").EnumerateArray().Select(p => p.GetProperty("key").GetString()));

        foreach (var file in after)
        {
            var response = await MediaApi.PublicAsync(app, Host, MediaApi.PublicPath(file.Id, file.Extension));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    private static async Task<List<MediaFile>> RowsAsync(QuickBuilderApp app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<MediaDbContext>().MediaFiles
            .AcrossAllSites("Test inspection of the upgraded library.")
            .AsNoTracking()
            .ToListAsync();
    }

    private static async Task<long> CountAsync(QuickBuilderApp app, string sql)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var connection = scope.ServiceProvider.GetRequiredService<MediaDbContext>().Database.GetDbConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private sealed class NoSite : ISiteContext
    {
        public static readonly NoSite Instance = new();

        public Guid? SiteId => null;

        public bool HasSite => false;
    }
}
