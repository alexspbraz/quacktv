using Microsoft.Data.Sqlite;

namespace QuackTV.Tests;

/// <summary>
/// Removes a test's temporary folder. SQLite (or a virus scanner) can hold the database for a moment after the last
/// query, and tests running in parallel share the connection pool, so one attempt is not enough.
/// </summary>
internal static class TestFolder
{
    public static void Delete(string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            SqliteConnection.ClearAllPools();
            try
            {
                Directory.Delete(path, recursive: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 100)
            {
                Thread.Sleep(100);
            }
        }
    }
}
