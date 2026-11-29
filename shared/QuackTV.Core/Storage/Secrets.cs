using System.Security.Cryptography;
using System.Text;

namespace QuackTV.Core.Storage;

/// <summary>Encrypts playlist and guide addresses, which often embed the account password.</summary>
internal sealed class Secrets(string folder)
{
    private const int NonceSize = 12, TagSize = 16, KeySize = 32;
    private byte[]? _key;

    // Windows: DPAPI, current user.
    // shortcut: elsewhere the key is an owner-only file beside the library, so anything running as the user can read it;
    // move it to the desktop keyring (libsecret) if that is not enough.
    public string Protect(string text)
    {
        var plain = Encoding.UTF8.GetBytes(text);
        if (OperatingSystem.IsWindows())
            return Convert.ToBase64String(ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser));

        var data = new byte[NonceSize + TagSize + plain.Length];
        RandomNumberGenerator.Fill(data.AsSpan(0, NonceSize));
        using var aes = new AesGcm(Key(), TagSize);
        aes.Encrypt(data.AsSpan(0, NonceSize), plain, data.AsSpan(NonceSize + TagSize), data.AsSpan(NonceSize, TagSize));
        return Convert.ToBase64String(data);
    }

    /// <returns>Empty when the value was encrypted elsewhere: the user has to enter the address again.</returns>
    public string Reveal(string stored)
    {
        try
        {
            var data = Convert.FromBase64String(stored);
            if (OperatingSystem.IsWindows())
                return Encoding.UTF8.GetString(ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser));

            if (data.Length < NonceSize + TagSize) return "";
            var plain = new byte[data.Length - NonceSize - TagSize];
            using var aes = new AesGcm(Key(), TagSize);
            aes.Decrypt(data.AsSpan(0, NonceSize), data.AsSpan(NonceSize + TagSize), data.AsSpan(NonceSize, TagSize), plain);
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return "";
        }
    }

    private byte[] Key()
    {
        if (_key != null) return _key;
        var path = Path.Combine(folder, "secret.key");
        if (!File.Exists(path))
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            // Written aside and moved, so a crash never leaves a short key behind.
            var temp = $"{path}.{Guid.NewGuid():N}";
            using (var file = new FileStream(temp, options)) file.Write(RandomNumberGenerator.GetBytes(KeySize));
            try { File.Move(temp, path); }
            catch (IOException) when (File.Exists(path)) { File.Delete(temp); } // another thread made it first
        }
        return _key = File.ReadAllBytes(path);
    }
}
