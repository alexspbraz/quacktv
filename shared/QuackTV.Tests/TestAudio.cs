namespace QuackTV.Tests;

internal static class TestAudio
{
    internal static void WriteSilence(string path, int seconds)
    {
        const int rate = 8000;
        using var w = new BinaryWriter(File.Create(path));
        var bytes = rate * seconds * 2;
        w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVEfmt "u8);
        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(bytes); w.Write(new byte[bytes]);
    }
}
