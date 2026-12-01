using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using QuickBuilder.Media.Infrastructure;
using QuickBuilder.Shared.Kernel.Results;

namespace QuickBuilder.Media.Domain;

/// <summary>The format a crop is saved in (070 FR-006a, research IP-06).</summary>
internal enum OutputFormat
{
    /// <summary>The original's own format.</summary>
    Original,
    Jpeg,
    Png,
    Webp,
}

/// <summary>Output formats by their wire names, and the file type each one makes.</summary>
internal static class OutputFormats
{
    public static string Name(OutputFormat format) => format switch
    {
        OutputFormat.Original => "original",
        OutputFormat.Jpeg => "jpeg",
        OutputFormat.Png => "png",
        OutputFormat.Webp => "webp",
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
    };

    public static bool TryParse(string? name, out OutputFormat format)
    {
        switch (name)
        {
            case "original":
                format = OutputFormat.Original;
                return true;
            case "jpeg":
                format = OutputFormat.Jpeg;
                return true;
            case "png":
                format = OutputFormat.Png;
                return true;
            case "webp":
                format = OutputFormat.Webp;
                return true;
            default:
                format = OutputFormat.Original;
                return false;
        }
    }

    /// <summary>The file type a crop of a <paramref name="source"/> file comes out as.</summary>
    public static MediaFileType TypeFor(OutputFormat format, MediaFileType source) => format switch
    {
        OutputFormat.Original => source,
        OutputFormat.Jpeg => MediaFileType.Jpeg,
        OutputFormat.Png => MediaFileType.Png,
        OutputFormat.Webp => MediaFileType.WebP,
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
    };
}

/// <summary>One preset the product ships (070 FR-018, data-model.md §1).</summary>
/// <param name="Key">Stable and never reused; the admin shows <c>media.presets.builtin.&lt;key&gt;</c>.</param>
/// <param name="Name">English, for uniqueness checks only.</param>
internal sealed record BuiltInPreset(string Key, string Name, int Width, int Height, OutputFormat Format);

internal static class BuiltInPresets
{
    /// <summary>In the order a new site lists them.</summary>
    public static readonly IReadOnlyList<BuiltInPreset> All =
    [
        new("banner", "Banner / hero", 1920, 600, OutputFormat.Original),
        new("social", "Social share", 1200, 630, OutputFormat.Jpeg),
        new("square", "Square", 1080, 1080, OutputFormat.Original),
        new("portrait", "Portrait / story", 1080, 1920, OutputFormat.Original),
        new("card", "Card", 800, 600, OutputFormat.Original),
        new("thumbnail", "Thumbnail", 400, 400, OutputFormat.Original),
    ];

    public static BuiltInPreset? Find(string? key) => All.FirstOrDefault(p => p.Key == key);
}

/// <summary>One entry of a site's list, as stored and as saved.</summary>
internal abstract record PresetEntry
{
    private PresetEntry()
    {
    }

    /// <summary>A built-in preset's place in the list, and whether the site hides it.</summary>
    public sealed record BuiltIn(string Key, bool Hidden) : PresetEntry;

    /// <summary>A preset of the site's own. <paramref name="Id"/> is null for a new one, until saved.</summary>
    public sealed record Custom(Guid? Id, string Name, int Width, int Height, OutputFormat Format) : PresetEntry;
}

/// <summary>A preset with everything filled in, as the API returns it and crops use it.</summary>
/// <param name="Name">A custom preset's name; null for built-ins, which the admin names.</param>
internal sealed record ResolvedPreset(string? Key, Guid? Id, string? Name, int Width, int Height, OutputFormat Format, bool Hidden)
{
    public bool IsBuiltIn => Key is not null;
}

/// <summary>One thing wrong with a list being saved.</summary>
internal sealed record PresetProblem(int Index, string Field, string Code);

/// <summary>The outcome of <see cref="ImagePresetList.Validate"/>.</summary>
/// <param name="Index">For a name clash: the later entry.</param>
/// <param name="WithIndex">For a name clash: the entry it clashes with.</param>
internal sealed record PresetValidation(ImagePresetList? List, Error? Error, IReadOnlyList<PresetProblem> Problems, int? Index, int? WithIndex)
{
    public bool IsValid => List is not null;
}

/// <summary>
/// A site's ordered preset list: built-ins it shows or hides, and its own (070 data-model.md §2,
/// research IP-09).
/// </summary>
/// <remarks>
/// Every built-in appears exactly once. <see cref="FromJson"/> normalises what is stored,
/// appending built-ins added by a later release and dropping ones it removed, so reading never
/// fails. <see cref="Validate"/> is strict, for what members save and archives carry.
/// </remarks>
internal sealed class ImagePresetList
{
    public const int MaxCustom = 50;

    public const int MaxNameLength = 60;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private ImagePresetList(IReadOnlyList<PresetEntry> entries)
    {
        Entries = entries;
    }

    public IReadOnlyList<PresetEntry> Entries { get; }

    /// <summary>What a site that never saved its list has: every built-in, shown, in order.</summary>
    public static ImagePresetList Defaults { get; } =
        new([.. BuiltInPresets.All.Select(p => (PresetEntry)new PresetEntry.BuiltIn(p.Key, Hidden: false))]);

    /// <summary>A stored list, normalised.</summary>
    public static ImagePresetList FromJson(string json)
    {
        var rows = JsonSerializer.Deserialize<List<EntryJson>>(json, Json) ?? [];
        var entries = new List<PresetEntry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var row in rows)
        {
            if (row.Kind == "builtin")
            {
                if (BuiltInPresets.Find(row.Key) is { } builtIn && seen.Add(builtIn.Key))
                {
                    entries.Add(new PresetEntry.BuiltIn(builtIn.Key, row.Hidden));
                }
            }
            else if (row.Kind == "custom" && row.Id is { } id && row.Name is { } name
                && OutputFormats.TryParse(row.Format, out var format))
            {
                entries.Add(new PresetEntry.Custom(id, name, row.Width, row.Height, format));
            }
        }

        foreach (var builtIn in BuiltInPresets.All.Where(p => !seen.Contains(p.Key)))
        {
            entries.Add(new PresetEntry.BuiltIn(builtIn.Key, Hidden: false));
        }

        return new ImagePresetList(entries);
    }

    /// <summary>
    /// Checks a list a member or an archive wants to save. New custom presets get v7 ids; names
    /// are trimmed and cleaned.
    /// </summary>
    public static PresetValidation Validate(IReadOnlyList<PresetEntry> entries, long maxPixels)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var problems = new List<PresetProblem>();
        var cleaned = new List<PresetEntry>(entries.Count);
        var builtInsSeen = new HashSet<string>(StringComparer.Ordinal);
        var ids = new HashSet<Guid>();
        var customCount = 0;

        for (var i = 0; i < entries.Count; i++)
        {
            switch (entries[i])
            {
                case PresetEntry.BuiltIn builtIn:
                    if (BuiltInPresets.Find(builtIn.Key) is null)
                    {
                        problems.Add(new(i, "key", "unknown"));
                    }
                    else if (!builtInsSeen.Add(builtIn.Key))
                    {
                        problems.Add(new(i, "key", "duplicate"));
                    }

                    cleaned.Add(builtIn);
                    break;

                case PresetEntry.Custom custom:
                    customCount++;
                    var name = CleanName(custom.Name);
                    if (name.Length == 0)
                    {
                        problems.Add(new(i, "name", "required"));
                    }
                    else if (name.Length > MaxNameLength)
                    {
                        problems.Add(new(i, "name", "too_long"));
                    }

                    if (custom.Width is < CropPlan.MinSide or > CropPlan.MaxSide)
                    {
                        problems.Add(new(i, "width", "out_of_range"));
                    }

                    if (custom.Height is < CropPlan.MinSide or > CropPlan.MaxSide)
                    {
                        problems.Add(new(i, "height", "out_of_range"));
                    }

                    if ((long)custom.Width * custom.Height > maxPixels)
                    {
                        problems.Add(new(i, "width", "over_pixel_limit"));
                    }

                    var id = custom.Id ?? Guid.CreateVersion7();
                    if (!ids.Add(id))
                    {
                        problems.Add(new(i, "id", "duplicate"));
                    }

                    cleaned.Add(custom with { Id = id, Name = name });
                    break;

                default:
                    problems.Add(new(i, "kind", "unknown"));
                    break;
            }
        }

        foreach (var missing in BuiltInPresets.All.Where(p => !builtInsSeen.Contains(p.Key)))
        {
            problems.Add(new(-1, "key", $"missing:{missing.Key}"));
        }

        if (problems.Count > 0)
        {
            return new PresetValidation(null, MediaErrors.InvalidPresets, problems, null, null);
        }

        if (customCount > MaxCustom)
        {
            return new PresetValidation(null, MediaErrors.PresetLimit, [], null, null);
        }

        var names = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < cleaned.Count; i++)
        {
            var key = Shared.Kernel.Text.SearchText.Normalise(DisplayName(cleaned[i]));
            if (names.TryGetValue(key, out var earlier))
            {
                return new PresetValidation(null, MediaErrors.PresetNameTaken, [], i, earlier);
            }

            names[key] = i;
        }

        return new PresetValidation(new ImagePresetList(cleaned), null, [], null, null);
    }

    /// <summary>The list with every preset filled in, in order, hidden ones included.</summary>
    public IReadOnlyList<ResolvedPreset> Resolve() =>
    [
        .. Entries.Select(e => e switch
        {
            PresetEntry.BuiltIn b when BuiltInPresets.Find(b.Key) is { } p =>
                new ResolvedPreset(p.Key, null, null, p.Width, p.Height, p.Format, b.Hidden),
            PresetEntry.Custom c => new ResolvedPreset(null, c.Id, c.Name, c.Width, c.Height, c.Format, Hidden: false),
            _ => throw new InvalidOperationException("A preset list holds only built-in and custom entries."),
        }),
    ];

    /// <summary>A shown preset by built-in key or custom id; null when unknown or hidden.</summary>
    public ResolvedPreset? Find(string? keyOrId)
    {
        if (string.IsNullOrEmpty(keyOrId))
        {
            return null;
        }

        var id = Guid.TryParse(keyOrId, out var parsed) ? parsed : (Guid?)null;
        return Resolve().FirstOrDefault(p => !p.Hidden && (p.Key == keyOrId || (id is not null && p.Id == id)));
    }

    public string ToJson() => JsonSerializer.Serialize(
        Entries.Select(e => e switch
        {
            PresetEntry.BuiltIn b => new EntryJson { Kind = "builtin", Key = b.Key, Hidden = b.Hidden },
            PresetEntry.Custom c => new EntryJson
            {
                Kind = "custom",
                Id = c.Id,
                Name = c.Name,
                Width = c.Width,
                Height = c.Height,
                Format = OutputFormats.Name(c.Format),
            },
            _ => throw new InvalidOperationException("A preset list holds only built-in and custom entries."),
        }),
        Json);

    private static string DisplayName(PresetEntry entry) => entry switch
    {
        PresetEntry.BuiltIn b => BuiltInPresets.Find(b.Key)?.Name ?? b.Key,
        PresetEntry.Custom c => c.Name,
        _ => string.Empty,
    };

    /// <summary>Trimmed, with control and format characters removed (as alternative text is).</summary>
    private static string CleanName(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            var category = char.GetUnicodeCategory(c);
            if (category is not UnicodeCategory.Control and not UnicodeCategory.Format)
            {
                builder.Append(c);
            }
        }

        return builder.ToString().Trim();
    }

    /// <summary>The stored and archived shape of one entry (data-model.md §2).</summary>
    internal sealed class EntryJson
    {
        public string Kind { get; set; } = string.Empty;

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Key { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Hidden { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public Guid? Id { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Name { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int Width { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int Height { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Format { get; set; }
    }
}
