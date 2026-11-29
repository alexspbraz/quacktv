using System.Text.Json;
using System.Text.Json.Nodes;
using QuackTV.Core.Epg;
using QuackTV.Core.Localization;
using QuackTV.Core.Playlists;
using QuackTV.Core.Settings;

namespace QuackTV.Core.Storage;

/// <summary>
/// The user's setup as JSON, in the Android app's format (version 1) so a backup moves between all three apps.
/// Channels and guides are downloaded again, so they are not included.
/// </summary>
public static class Backup
{
    private const int MaxLength = 8 * 1024 * 1024;

    public static string Export(Library library, AppSettings settings, bool includeAddresses)
    {
        var playlists = new JsonArray();
        foreach (var p in library.Playlists())
        {
            var entry = new JsonObject { ["name"] = p.Name, ["refreshHours"] = p.RefreshHours, ["epgHours"] = p.EpgHours };
            if (includeAddresses)
            {
                entry["source"] = p.Source;
                entry["epg"] = p.EpgOverride ?? "";
            }
            entry["favourites"] = Strings(library.FavouriteKeys(p.Id));
            entry["hidden"] = Strings(library.HiddenKeys(p.Id));
            entry["hiddenGroups"] = Strings(library.HiddenGroupNames(p.Id));
            entry["mappings"] = new JsonObject(library.ManualMappings(p.Id).Select(m => KeyValuePair.Create(m.Key, (JsonNode?)m.XmltvId)));
            entry["groupEdits"] = Edits(library.GroupEdits(p.Id));
            entry["channelEdits"] = Edits(library.ChannelEdits(p.Id));
            playlists.Add(entry);
        }
        var root = new JsonObject
        {
            ["version"] = 1,
            ["playlists"] = playlists,
            ["settings"] = new JsonObject
            {
                ["buffer"] = settings.BufferSeconds, ["reconnect"] = settings.AutoReconnect,
                ["subtitleLanguage"] = settings.SubtitleLanguage, ["audioLanguage"] = settings.AudioLanguage, ["subtitleSize"] = settings.SubtitlePercent,
                ["light"] = settings.Theme == "Light", ["logos"] = settings.ShowLogos, ["posterGrid"] = settings.PosterGrid, ["sortByName"] = settings.SortByName,
                ["startOnLast"] = settings.PlayLastOnStart, ["guideOffset"] = settings.GuideOffsetHours,
                ["language"] = settings.Language == "System" ? "" : settings.Language,
            },
        };
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });

        static JsonArray Strings(IEnumerable<string> values) => new(values.Select(v => (JsonNode?)v).ToArray());
        static JsonArray Edits(IEnumerable<(string Source, string? Name, int? Kind)> edits) => new(edits.Select(e =>
            (JsonNode?)new JsonObject { ["source"] = e.Source, ["name"] = e.Name, ["kind"] = e.Kind }).ToArray());
    }

    /// <returns>The ids of the playlists added or updated.</returns>
    public static IReadOnlyList<long> Import(Library library, AppSettings settings, string json) =>
        Import(library, settings, json, out _, out _);

    /// <summary>
    /// Adds the playlists of a backup and applies its settings. The file is untrusted: only web addresses are added.
    /// A playlist already here (same address, or same name when the backup has no usable address) gets the
    /// backup's favourites, hidden items, guide choices and edits.
    /// </summary>
    /// <param name="updated">How many of the returned playlists were already here.</param>
    /// <param name="skipped">Entries with nothing to attach them to: no address, and no playlist of that name.</param>
    /// <returns>The ids of the playlists added or updated.</returns>
    public static IReadOnlyList<long> Import(Library library, AppSettings settings, string json, out int updated, out int skipped)
    {
        (updated, skipped) = (0, 0);
        var notBackup = new InvalidDataException(L.T("This is not a QuackTV backup."));
        if (json.Length > MaxLength) throw notBackup;
        JsonDocument document;
        try { document = JsonDocument.Parse(json); }
        catch (JsonException) { throw notBackup; }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Number(root, "version") != 1
                || !root.TryGetProperty("playlists", out var playlists) || playlists.ValueKind != JsonValueKind.Array) throw notBackup;

            var added = new List<long>();
            foreach (var entry in playlists.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object).Take(100))
            {
                var source = Text(entry, "source") ?? "";
                var existing = Web(source)
                    ? library.Playlists().FirstOrDefault(p => p.Source == source)
                    : library.Playlists().FirstOrDefault(p => p.Name.Equals(Text(entry, "name"), StringComparison.OrdinalIgnoreCase));
                if (existing is null && !Web(source))
                {
                    skipped++;
                    continue;
                }
                long id;
                if (existing is not null)
                {
                    if (added.Contains(existing.Id)) continue; // two entries for one playlist: the first wins
                    id = existing.Id;
                    updated++;
                }
                else
                {
                    var name = Text(entry, "name") is { Length: > 0 } given ? given : new Uri(source).Host;
                    id = library.AddPlaylist(name, source, Math.Clamp(Number(entry, "refreshHours") ?? 24, 0, 168));
                    // Several guides, one a line. Only web addresses are taken; the text is kept as typed if all are.
                    var epg = Text(entry, "epg")?.Trim();
                    var guides = GuideList.Split(epg);
                    var web = guides.Where(Web).ToArray();
                    library.SetGuideSettings(id, web.Length == 0 ? null : web.Length == guides.Count ? epg : string.Join('\n', web), Math.Clamp(Number(entry, "epgHours") ?? 12, 0, 168));
                }

                // Android writes channel keys in lower case, this app in upper case.
                foreach (var key in Strings(entry, "favourites")) library.SetFavourite(id, key.ToUpperInvariant(), true);
                foreach (var key in Strings(entry, "hidden")) library.SetHidden(id, key.ToUpperInvariant(), true);
                foreach (var group in Strings(entry, "hiddenGroups")) library.SetGroupHidden(id, group, true);
                if (entry.TryGetProperty("mappings", out var mappings) && mappings.ValueKind == JsonValueKind.Object)
                    foreach (var m in mappings.EnumerateObject())
                        if (m.Value.ValueKind == JsonValueKind.String) library.RestoreMapping(id, m.Name.ToUpperInvariant(), m.Value.GetString()!);
                Edits(entry, "groupEdits", true);
                Edits(entry, "channelEdits", false);
                added.Add(id);

                void Edits(JsonElement from, string property, bool wholeGroup)
                {
                    if (!from.TryGetProperty(property, out var list) || list.ValueKind != JsonValueKind.Array) return;
                    foreach (var e in list.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object))
                        if (Text(e, "source") is { } key)
                            library.RestoreEdit(id, wholeGroup, wholeGroup ? key : key.ToUpperInvariant(), Text(e, "name"),
                                Number(e, "kind") is >= 0 and <= 2 and var kind ? kind : null);
                }
            }

            if (root.TryGetProperty("settings", out var s) && s.ValueKind == JsonValueKind.Object) Apply(s, settings);
            return added;
        }
    }

    private static void Apply(JsonElement s, AppSettings settings)
    {
        if (Number(s, "buffer") is { } buffer) settings.BufferSeconds = Math.Clamp(buffer, 0, 60);
        if (Flag(s, "reconnect") is { } reconnect) settings.AutoReconnect = reconnect;
        if (Text(s, "subtitleLanguage") is { } subtitles) settings.SubtitleLanguage = AppSettings.LanguageList(subtitles);
        if (Text(s, "audioLanguage") is { } audio) settings.AudioLanguage = AppSettings.LanguageList(audio);
        if (Number(s, "subtitleSize") is { } size) settings.SubtitlePercent = Math.Clamp(size, 50, 300);
        if (Flag(s, "light") is { } light) settings.Theme = light ? "Light" : "Dark";
        if (Flag(s, "logos") is { } logos) settings.ShowLogos = logos;
        if (Flag(s, "posterGrid") is { } grid) settings.PosterGrid = grid;
        if (Flag(s, "sortByName") is { } byName) settings.SortByName = byName;
        if (Flag(s, "startOnLast") is { } last) settings.PlayLastOnStart = last;
        if (Number(s, "guideOffset") is { } offset) settings.GuideOffsetHours = Math.Clamp(offset, -12, 12);
        if (Text(s, "language") is { } language) settings.Language = language.Length == 0 ? "System" : language;
    }

    private static bool Web(string address) => PlaylistService.IsRemote(address) && Uri.TryCreate(address, UriKind.Absolute, out _)
        && !address.Any(char.IsControl);

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static int? Number(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;

    private static bool? Flag(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;

    private static IEnumerable<string> Strings(JsonElement e, string name) =>
        e.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!) : [];
}
