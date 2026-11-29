using System.Text;
using QuackTV.Core.Epg;
using QuackTV.Core.Playlists;
using QuackTV.Core.Storage;
using QuackTV.Core.ViewModels;

namespace QuackTV.Tests;

public sealed class RefusedLoginTests
{
    private static async Task<int> PlaylistsAfterAdding(string login)
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var library = new Library(Path.Combine(dir, "db"));
        var http = PlaylistService.CreateHttpClient();
        using var web = new WebFake(_ => (200, Encoding.UTF8.GetBytes(login), null));
        var model = new LibraryViewModel(library, new PlaylistService(library, http, dir), new EpgService(library, http, dir), _ => { });

        await model.SaveAsync(null, "X", XtreamAccount.From(web.Address, "me", "wrong")!.Source, 0);

        return library.Playlists().Count;
    }

    [Fact]
    public async Task A_new_login_the_provider_refuses_is_not_kept() =>
        Assert.Equal(0, await PlaylistsAfterAdding("""{"user_info":{"auth":0}}"""));

    [Fact]
    public async Task A_new_login_that_fails_for_another_reason_stays_to_be_retried() =>
        Assert.Equal(1, await PlaylistsAfterAdding("not json"));
}
