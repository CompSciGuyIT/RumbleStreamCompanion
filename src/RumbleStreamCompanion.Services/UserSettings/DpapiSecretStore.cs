using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace RumbleStreamCompanion.Services.UserSettings;

/// <summary>
/// Encrypts and decrypts secret strings using Windows DPAPI
/// (<see cref="ProtectedData"/>) scoped to the current user (contracts §6).
/// Ciphertext is stored as a Base64 string with a <see cref="CipherPrefix"/>
/// marker so plaintext values can be detected for one-time migration.
/// </summary>
[SupportedOSPlatform("windows")]
public static class DpapiSecretStore
{
    /// <summary>
    /// Prefix prepended to DPAPI ciphertext to distinguish it from plaintext.
    /// If a stored value starts with this prefix, it is encrypted; otherwise
    /// it is legacy plaintext that needs migration.
    /// </summary>
    public const string CipherPrefix = "dpapi:";

    /// <summary>
    /// Optional entropy bytes added to the DPAPI scope. Using a fixed
    /// application-specific salt prevents other apps running as the same
    /// user from decrypting our secrets (belt-and-suspenders — DPAPI's
    /// CurrentUser scope already isolates per-user).
    /// </summary>
    private static readonly byte[] Entropy =
        "RumbleStreamCompanion.v5"u8.ToArray();

    /// <summary>
    /// Encrypts <paramref name="plaintext"/> and returns a prefixed Base64 string.
    /// </summary>
    public static string Encrypt(string plaintext)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        if (plaintext.Length == 0)
            return string.Empty;

        var bytes = Encoding.UTF8.GetBytes(plaintext);
        var cipher = ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser);
        return CipherPrefix + Convert.ToBase64String(cipher);
    }

    /// <summary>
    /// Decrypts a value previously encrypted by <see cref="Encrypt"/>.
    /// The <see cref="CipherPrefix"/> must be present.
    /// </summary>
    /// <exception cref="ArgumentException">Value does not start with <see cref="CipherPrefix"/>.</exception>
    public static string Decrypt(string ciphertext)
    {
        ArgumentNullException.ThrowIfNull(ciphertext);
        if (ciphertext.Length == 0)
            return string.Empty;

        if (!ciphertext.StartsWith(CipherPrefix, StringComparison.Ordinal))
            throw new ArgumentException(
                $"Value does not start with the expected prefix '{CipherPrefix}'.",
                nameof(ciphertext));

        var base64 = ciphertext[CipherPrefix.Length..];
        var cipher = Convert.FromBase64String(base64);
        var plain = ProtectedData.Unprotect(cipher, Entropy, DataProtectionScope.CurrentUser);
        return Encoding.UTF8.GetString(plain);
    }

    /// <summary>
    /// Returns <c>true</c> if the value is DPAPI-encrypted (starts with <see cref="CipherPrefix"/>).
    /// </summary>
    public static bool IsEncrypted(string? value)
    {
        return value is not null && value.StartsWith(CipherPrefix, StringComparison.Ordinal);
    }

    /// <summary>
    /// Returns the decrypted value. If already plaintext (no prefix), returns as-is.
    /// Empty/null values are returned as empty string.
    /// </summary>
    public static string DecryptOrPassthrough(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        return IsEncrypted(value) ? Decrypt(value) : value;
    }
}
