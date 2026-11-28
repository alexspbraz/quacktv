using System.Globalization;

namespace QuackTV.Core.Logging;

/// <summary>One text file a day, kept for a week. Every line is redacted on the way in.</summary>
public sealed class FileLog : IDisposable
{
    private const long MaxBytes = 10 * 1024 * 1024;
    private static readonly TimeSpan Keep = TimeSpan.FromDays(7);
    private readonly object _gate = new();
    private readonly string _directory;
    private StreamWriter? _writer;
    private string _day = "";

    public FileLog(string directory)
    {
        _directory = directory;
        Directory.CreateDirectory(directory);
        foreach (var old in Directory.GetFiles(directory, "quacktv-*.log"))
            if (DateTime.UtcNow - File.GetLastWriteTimeUtc(old) > Keep) File.Delete(old);
    }

    public void Write(string level, string message)
    {
        var now = DateTime.Now;
        var line = $"{now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)} {level,-5} " +
                   Redactor.Redact(message).ReplaceLineEndings(" | ");
        lock (_gate)
        {
            try
            {
                var day = now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
                if (day != _day)
                {
                    _writer?.Dispose();
                    var stream = new FileStream(Path.Combine(_directory, $"quacktv-{day}.log"), FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                    (_writer, _day) = (new StreamWriter(stream) { AutoFlush = true }, day);
                }
                if (_writer!.BaseStream.Length < MaxBytes) _writer.WriteLine(line);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // logging must never take the player down
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _writer?.Dispose();
            (_writer, _day) = (null, "");
        }
    }
}

/// <summary>The application's log. Silent until the application opens it, so libraries and tests can call it freely.</summary>
public static class Log
{
    public static FileLog? Target { get; set; }

    public static void Info(string message) => Target?.Write("info", message);
    public static void Warn(string message) => Target?.Write("warn", message);
    public static void Error(string message) => Target?.Write("error", message);
}
