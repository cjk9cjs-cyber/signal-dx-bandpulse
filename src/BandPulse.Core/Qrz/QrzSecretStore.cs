using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using BandPulse.Services;

namespace BandPulse.Qrz;

/// <summary>
/// Stores the QRZ password outside settings.json.
/// Windows uses the current-user data protection API. Other systems use a
/// local AES key that only this user account can read.
/// </summary>
public sealed class QrzSecretStore
{
    const string Header = "BPQRZ1";
    readonly string _secretPath;
    readonly string _keyPath;

    public QrzSecretStore(string? directory = null)
    {
        string dir = directory ?? AppPaths.DataDirectory;
        Directory.CreateDirectory(dir);
        _secretPath = Path.Combine(dir, "qrz-login.bin");
        _keyPath = Path.Combine(dir, "qrz-login.key");
    }

    public bool HasPassword
    {
        get
        {
            try { return !string.IsNullOrEmpty(Load()); }
            catch { return false; }
        }
    }

    public void Save(string? password)
    {
        if (string.IsNullOrEmpty(password))
        {
            Clear();
            return;
        }

        byte[] plain = Encoding.UTF8.GetBytes(password);
        byte[] packed = OperatingSystem.IsWindows()
            ? ProtectWindows(plain)
            : ProtectAes(plain);
        File.WriteAllBytes(_secretPath, packed);
        Restrict(_secretPath);
    }

    public string? Load()
    {
        if (!File.Exists(_secretPath)) return null;
        byte[] packed = File.ReadAllBytes(_secretPath);
        byte[] plain = OperatingSystem.IsWindows()
            ? UnprotectWindows(packed)
            : UnprotectAes(packed);
        return Encoding.UTF8.GetString(plain);
    }

    public void Clear()
    {
        TryDelete(_secretPath);
    }

    [SupportedOSPlatform("windows")]
    static byte[] ProtectWindows(byte[] plain)
    {
        byte[] protectedBytes = ProtectedData.Protect(plain, OptionalEntropy(), DataProtectionScope.CurrentUser);
        byte[] header = Encoding.ASCII.GetBytes(Header);
        var packed = new byte[header.Length + protectedBytes.Length];
        Buffer.BlockCopy(header, 0, packed, 0, header.Length);
        Buffer.BlockCopy(protectedBytes, 0, packed, header.Length, protectedBytes.Length);
        return packed;
    }

    [SupportedOSPlatform("windows")]
    static byte[] UnprotectWindows(byte[] packed)
    {
        byte[] header = Encoding.ASCII.GetBytes(Header);
        if (packed.Length <= header.Length || !packed.AsSpan(0, header.Length).SequenceEqual(header))
            throw new CryptographicException("QRZ password file is not recognized.");
        return ProtectedData.Unprotect(packed.AsSpan(header.Length).ToArray(), OptionalEntropy(), DataProtectionScope.CurrentUser);
    }

    byte[] ProtectAes(byte[] plain)
    {
        byte[] key = LoadOrCreateKey();
        byte[] nonce = RandomNumberGenerator.GetBytes(12);
        byte[] cipher = new byte[plain.Length];
        byte[] tag = new byte[16];
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(nonce, plain, cipher, tag);
        byte[] header = Encoding.ASCII.GetBytes(Header);
        var packed = new byte[header.Length + nonce.Length + tag.Length + cipher.Length];
        int offset = 0;
        Buffer.BlockCopy(header, 0, packed, offset, header.Length); offset += header.Length;
        Buffer.BlockCopy(nonce, 0, packed, offset, nonce.Length); offset += nonce.Length;
        Buffer.BlockCopy(tag, 0, packed, offset, tag.Length); offset += tag.Length;
        Buffer.BlockCopy(cipher, 0, packed, offset, cipher.Length);
        return packed;
    }

    byte[] UnprotectAes(byte[] packed)
    {
        byte[] header = Encoding.ASCII.GetBytes(Header);
        if (packed.Length < header.Length + 12 + 16 || !packed.AsSpan(0, header.Length).SequenceEqual(header))
            throw new CryptographicException("QRZ password file is not recognized.");
        byte[] key = LoadOrCreateKey();
        int offset = header.Length;
        byte[] nonce = packed.AsSpan(offset, 12).ToArray(); offset += 12;
        byte[] tag = packed.AsSpan(offset, 16).ToArray(); offset += 16;
        byte[] cipher = packed.AsSpan(offset).ToArray();
        byte[] plain = new byte[cipher.Length];
        using var aes = new AesGcm(key, 16);
        aes.Decrypt(nonce, cipher, tag, plain);
        return plain;
    }

    byte[] LoadOrCreateKey()
    {
        if (File.Exists(_keyPath))
        {
            byte[] existing = File.ReadAllBytes(_keyPath);
            if (existing.Length == 32) return existing;
        }
        byte[] key = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(_keyPath, key);
        Restrict(_keyPath);
        return key;
    }

    static byte[] OptionalEntropy() => Encoding.UTF8.GetBytes("SignalDxBandPulse.Qrz");

    static void Restrict(string path)
    {
        try
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch
        {
            // Best effort. The file still lives in the user's data folder.
        }
    }

    static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // Ignore a locked secret file.
        }
    }
}
