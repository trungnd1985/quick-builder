using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace QuickBuilder.IntegrationTests.Media;

/// <summary>Requests of 070 contracts/media-api.yaml (crops, image presets), for tests.</summary>
internal static class CropApi
{
    public static string PresetsPath(Guid siteId) => $"/api/v1/media/sites/{siteId}/image-presets";

    public static string CropsPath(Guid siteId, Guid fileId) => $"{LibraryApi.FilePath(siteId, fileId)}/crops";

    public static Task<HttpResponseMessage> PresetsAsync(HttpClient client, Guid siteId) =>
        client.GetAsync(new Uri(PresetsPath(siteId), UriKind.Relative));

    public static async Task<JsonElement> PresetsOkAsync(HttpClient client, Guid siteId) =>
        await LibraryApi.OkAsync<JsonElement>(await PresetsAsync(client, siteId).ConfigureAwait(false)).ConfigureAwait(false);

    public static Task<HttpResponseMessage> SavePresetsAsync(HttpClient client, Guid siteId, long expectedRevision, JsonArray presets) =>
        client.PutAsJsonAsync(
            new Uri(PresetsPath(siteId), UriKind.Relative),
            new JsonObject { ["expectedRevision"] = expectedRevision, ["presets"] = presets },
            MediaApi.Json);

    /// <summary>The site's list as a save body: every entry as the GET returned it.</summary>
    public static JsonArray Editable(JsonElement list)
    {
        var array = new JsonArray();
        foreach (var preset in list.GetProperty("presets").EnumerateArray())
        {
            array.Add(preset.GetProperty("kind").GetString() == "builtin"
                ? new JsonObject { ["kind"] = "builtin", ["key"] = preset.GetProperty("key").GetString(), ["hidden"] = preset.GetProperty("hidden").GetBoolean() }
                : new JsonObject
                {
                    ["kind"] = "custom",
                    ["id"] = preset.GetProperty("id").GetString(),
                    ["name"] = preset.GetProperty("name").GetString(),
                    ["width"] = preset.GetProperty("width").GetInt32(),
                    ["height"] = preset.GetProperty("height").GetInt32(),
                    ["format"] = preset.GetProperty("format").GetString(),
                });
        }

        return array;
    }

    public static JsonObject Custom(string name, int width, int height, string format = "original", string? id = null) => new()
    {
        ["kind"] = "custom",
        ["id"] = id,
        ["name"] = name,
        ["width"] = width,
        ["height"] = height,
        ["format"] = format,
    };

    /// <summary>A crop request body (contracts/media-api.yaml <c>CropRequest</c>).</summary>
    public static JsonObject Request(
        int contentVersion,
        (int X, int Y, int Width, int Height) area,
        JsonObject target,
        Guid? attemptId = null,
        bool enlarge = false,
        string? format = null,
        string? fileName = null,
        string? altText = null)
    {
        var body = new JsonObject
        {
            ["attemptId"] = (attemptId ?? Guid.NewGuid()).ToString(),
            ["expectedContentVersion"] = contentVersion,
            ["area"] = new JsonObject { ["x"] = area.X, ["y"] = area.Y, ["width"] = area.Width, ["height"] = area.Height },
            ["target"] = target,
            ["enlarge"] = enlarge,
        };

        if (format is not null)
        {
            body["format"] = format;
        }

        if (fileName is not null)
        {
            body["fileName"] = fileName;
        }

        if (altText is not null)
        {
            body["altText"] = altText;
        }

        return body;
    }

    public static JsonObject Preset(string keyOrId) => new() { ["preset"] = keyOrId };

    public static JsonObject Size(int width, int height) => new() { ["width"] = width, ["height"] = height };

    public static JsonObject Free() => new() { ["free"] = true };

    public static Task<HttpResponseMessage> CropAsync(HttpClient client, Guid siteId, Guid fileId, JsonObject body) =>
        client.PostAsJsonAsync(new Uri(CropsPath(siteId, fileId), UriKind.Relative), body, MediaApi.Json);
}
