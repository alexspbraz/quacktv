using QuackTV.Core.Epg;
using QuackTV.Core.Playlists;
using QuackTV.Core.Settings;
using QuackTV.Core.Storage;

namespace QuackTV.Tests;

/// <summary>Favourite order, list sorting, guide time correction, "Continue watching" and backups.</summary>
public sealed class ParityTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("quacktv-parity-").FullName;
    private readonly Library _library;
    private readonly long _id;

    public ParityTests()
    {
        _library = new Library(Path.Combine(_dir, "p.db"));
        _id = _library.AddPlaylist("Ducks", "http://host.example/list.m3u", 6);
        _library.ReplaceChannels(_id, Channels(), () => null);
    }

    public void Dispose() => TestFolder.Delete(_dir);

    private static ChannelEntry[] Channels() =>
    [
        new("Charlie", "http://host.example/c.mp4") { Group = "Films", Kind = ChannelKind.Vod },
        new("Alpha", "http://host.example/a") { Group = "News", TvgId = "alpha" },
        new("Bravo", "http://host.example/b") { Group = "News" },
    ];

    private string[] Names(ChannelFilter filter) => _library.Channels(_id, filter, null).Select(c => c.Name).ToArray();

    private string Key(string name) => _library.Channels(_id, ChannelFilter.All, null).Single(c => c.Name == name).Key;

    [Fact]
    public void Favourites_keep_the_order_the_user_gives_them()
    {
        foreach (var name in new[] { "Bravo", "Charlie", "Alpha" }) _library.SetFavourite(_id, Key(name), true);
        Assert.Equal(["Bravo", "Charlie", "Alpha"], Names(ChannelFilter.Favourites));

        _library.MoveFavourite(_id, Key("Alpha"), -1);
        _library.MoveFavourite(_id, Key("Bravo"), -1); // already first: stays

        Assert.Equal(["Bravo", "Alpha", "Charlie"], Names(ChannelFilter.Favourites));
    }

    [Fact]
    public void Lists_can_be_sorted_by_name()
    {
        Assert.Equal(["Charlie", "Alpha", "Bravo"], Names(ChannelFilter.All));
        _library.SortByName = true;
        Assert.Equal(["Alpha", "Bravo", "Charlie"], Names(ChannelFilter.All));
    }

    [Fact]
    public void Continue_watching_lists_films_left_part_way()
    {
        Assert.Empty(Names(ChannelFilter.Continue));
        _library.SaveResume("http://host.example/c.mp4", 600, 5400);
        Assert.Equal(["Charlie"], Names(ChannelFilter.Continue));
    }

    [Fact]
    public void The_guide_time_correction_moves_every_programme()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        _library.ReplaceGuide(_id,
            [new EpgChannel("alpha", ["Alpha"], null), new Programme("alpha", now.ToUnixTimeSeconds(), now.AddHours(1).ToUnixTimeSeconds(), "Pond", null, null, null, null)],
            now.AddDays(-1), now.AddDays(7));
        _library.Rematch(_id);

        _library.GuideOffsetHours = 2;

        Assert.Equal(now.AddHours(2), Assert.Single(_library.Upcoming(_id, Key("Alpha"), now, 5)).Start);
        Assert.Empty(_library.OnAir(_id, now.AddMinutes(30)));
        Assert.Equal("Pond", _library.OnAir(_id, now.AddMinutes(150))[Key("Alpha")].Title);
        Assert.Equal(now.AddHours(2), Assert.Single(_library.SearchProgrammes(_id, "pond", now)).Airing.Start);
    }

    [Fact]
    public void A_backup_brings_everything_back_in_another_library()
    {
        _library.SetFavourite(_id, Key("Bravo"), true);
        _library.SetFavourite(_id, Key("Alpha"), true);
        _library.SetHidden(_id, Key("Charlie"), true);
        _library.RenameGroup(_id, "News", "Pond News");
        _library.SetMapping(_id, Key("Alpha"), "alpha");
        var settings = new AppSettings { SortByName = true, GuideOffsetHours = -1, SubtitlePercent = 150, Language = "pt-PT", AutoReconnect = false };

        var json = Backup.Export(_library, settings, includeAddresses: true);
        var other = new Library(Path.Combine(_dir, "other.db"));
        var restored = new AppSettings();
        var id = Assert.Single(Backup.Import(other, restored, json));
        other.ReplaceChannels(id, Channels(), () => null);

        Assert.Equal(["Bravo", "Alpha"], other.Channels(id, ChannelFilter.Favourites, null).Select(c => c.Name));
        Assert.Equal(["Charlie"], other.Channels(id, ChannelFilter.Hidden, null).Select(c => c.Name));
        Assert.Contains(other.Groups(id), g => g.Name == "Pond News");
        Assert.Equal("alpha", Assert.Single(other.ManualMappings(id)).XmltvId);
        Assert.Equal((true, -1, 150, "pt-PT", false),
            (restored.SortByName, restored.GuideOffsetHours, restored.SubtitlePercent, restored.Language, restored.AutoReconnect));
    }

    [Fact]
    public void A_backup_without_addresses_holds_no_address()
    {
        var json = Backup.Export(_library, new AppSettings(), includeAddresses: false);
        Assert.DoesNotContain("host.example", json);
        Assert.Empty(Backup.Import(new Library(Path.Combine(_dir, "none.db")), new AppSettings(), json));
    }

    [Fact]
    public void An_Android_backup_is_understood_and_unsafe_entries_are_skipped()
    {
        var lower = Key("Bravo").ToLowerInvariant();
        var json = $$$"""
            {"version":1,"playlists":[
              {"name":"Phone","source":"https://other.example/p.m3u","favourites":["{{{lower}}}"]},
              {"name":"Local","source":"C:\\Windows\\win.ini"},
              {"name":"Share","source":"\\\\attacker\\share\\a.m3u"},
              {"name":"Phone file","source":"content://media/1"}
            ],"settings":{"buffer":999,"guideOffset":99}}
            """;
        var other = new Library(Path.Combine(_dir, "android.db"));
        var settings = new AppSettings();

        var id = Assert.Single(Backup.Import(other, settings, json));

        Assert.Equal("Phone", Assert.Single(other.Playlists()).Name);
        Assert.Equal([lower.ToUpperInvariant()], other.FavouriteKeys(id));
        Assert.Equal((60, 12), (settings.BufferSeconds, settings.GuideOffsetHours));
        Assert.Throws<InvalidDataException>(() => Backup.Import(other, settings, "{ not json"));
        Assert.Throws<InvalidDataException>(() => Backup.Import(other, settings, """{"version":2,"playlists":[]}"""));
    }
}
