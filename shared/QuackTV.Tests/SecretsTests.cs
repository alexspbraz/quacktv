using QuackTV.Core.Storage;

namespace QuackTV.Tests;

public sealed class SecretsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("quacktv-secret-").FullName;

    public void Dispose() => TestFolder.Delete(_dir);

    [Fact]
    public void Addresses_are_encrypted_on_disk_and_read_back_after_reopening()
    {
        const string address = "http://host.example/get.php?username=someone&password=hunter2";
        var db = Path.Combine(_dir, "s.db");
        new Library(db).AddPlaylist("A", address, 0);

        Assert.Equal(address, Assert.Single(new Library(db).Playlists()).Source);
        foreach (var file in Directory.GetFiles(_dir))
        {
            try
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                Assert.DoesNotContain("hunter2", new StreamReader(stream).ReadToEnd());
            }
            catch (FileNotFoundException) { } // SQLite's side files go when another test empties the connection pool
        }
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(_dir, "secret.key")));
    }
}
