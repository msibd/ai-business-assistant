using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using MSI.AI.BusinessAssistant.Application.Abstractions;

namespace MSI.AI.BusinessAssistant.Infrastructure.Security;

public sealed class TokenEncryptionOptions
{
    public const string SectionName = "Security:TokenEncryption";

    /// <summary>Key version → base64 of 32 random bytes. Keep old versions until every token is re-encrypted.</summary>
    public Dictionary<string, string> Keys { get; set; } = [];

    public short CurrentVersion { get; set; } = 1;
}

/// <summary>
/// AES-256-GCM for channel tokens (SECURITY.md §4, decision D18). Stored layout: nonce(12) ‖ ciphertext ‖ tag(16).
/// The key comes from secrets (environment), never from the database, so a database leak alone does not reveal tokens.
/// </summary>
internal sealed class TokenProtector(IOptions<TokenEncryptionOptions> options) : ITokenProtector
{
    private const int NonceSize = 12;
    private const int TagSize = 16;

    public bool IsConfigured => TryKey(options.Value.CurrentVersion, out _);

    public (byte[] Ciphertext, short KeyVersion) Protect(string token)
    {
        var version = options.Value.CurrentVersion;
        if (!TryKey(version, out var key))
        {
            throw new InvalidOperationException("Token encryption key is not configured.");
        }

        var plain = Encoding.UTF8.GetBytes(token);
        var output = new byte[NonceSize + plain.Length + TagSize];
        var nonce = output.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, plain, output.AsSpan(NonceSize, plain.Length), output.AsSpan(NonceSize + plain.Length, TagSize));
        return (output, version);
    }

    public string Unprotect(byte[] ciphertext, short keyVersion)
    {
        if (!TryKey(keyVersion, out var key))
        {
            throw new InvalidOperationException($"Token encryption key version {keyVersion} is not configured.");
        }

        if (ciphertext.Length < NonceSize + TagSize)
        {
            throw new CryptographicException("Token ciphertext is too short.");
        }

        var length = ciphertext.Length - NonceSize - TagSize;
        var plain = new byte[length];
        using var aes = new AesGcm(key, TagSize);
        aes.Decrypt(ciphertext.AsSpan(0, NonceSize), ciphertext.AsSpan(NonceSize, length),
            ciphertext.AsSpan(NonceSize + length, TagSize), plain);
        return Encoding.UTF8.GetString(plain);
    }

    private bool TryKey(short version, out byte[] key)
    {
        key = [];
        if (!options.Value.Keys.TryGetValue(version.ToString(System.Globalization.CultureInfo.InvariantCulture), out var b64))
        {
            return false;
        }

        try
        {
            key = Convert.FromBase64String(b64);
        }
        catch (FormatException)
        {
            return false;
        }

        return key.Length == 32;
    }
}
