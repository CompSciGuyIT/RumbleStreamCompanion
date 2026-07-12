using System.Runtime.Versioning;
using FluentAssertions;
using RumbleStreamCompanion.Services.UserSettings;

namespace RumbleStreamCompanion.Services.Tests;

/// <summary>
/// Tests for <see cref="DpapiSecretStore"/>. These tests call DPAPI and will
/// only succeed on Windows. The RSC workstation is always Windows (contracts §1).
/// </summary>
[SupportedOSPlatform("windows")]
public class DpapiSecretStoreTests
{
    [Fact]
    public void Encrypt_Decrypt_RoundTrip()
    {
        const string secret = "my-super-secret-api-key-12345";

        var encrypted = DpapiSecretStore.Encrypt(secret);
        var decrypted = DpapiSecretStore.Decrypt(encrypted);

        decrypted.Should().Be(secret);
        encrypted.Should().StartWith(DpapiSecretStore.CipherPrefix);
        encrypted.Should().NotContain(secret);
    }

    [Fact]
    public void Encrypt_ProducesDifferentCiphertext_EachTime()
    {
        const string secret = "same-secret";
        var a = DpapiSecretStore.Encrypt(secret);
        var b = DpapiSecretStore.Encrypt(secret);

        // DPAPI uses random salt, so ciphertexts should differ.
        a.Should().NotBe(b);

        // But both should decrypt to the same value.
        DpapiSecretStore.Decrypt(a).Should().Be(secret);
        DpapiSecretStore.Decrypt(b).Should().Be(secret);
    }

    [Fact]
    public void Encrypt_EmptyString_ReturnsEmpty()
    {
        var result = DpapiSecretStore.Encrypt(string.Empty);
        result.Should().BeEmpty();
    }

    [Fact]
    public void Decrypt_EmptyString_ReturnsEmpty()
    {
        var result = DpapiSecretStore.Decrypt(string.Empty);
        result.Should().BeEmpty();
    }

    [Fact]
    public void IsEncrypted_NullOrEmpty_ReturnsFalse()
    {
        DpapiSecretStore.IsEncrypted(null).Should().BeFalse();
        DpapiSecretStore.IsEncrypted(string.Empty).Should().BeFalse();
    }

    [Fact]
    public void IsEncrypted_PlaintextValue_ReturnsFalse()
    {
        DpapiSecretStore.IsEncrypted("my-api-key").Should().BeFalse();
    }

    [Fact]
    public void IsEncrypted_EncryptedPrefix_ReturnsTrue()
    {
        DpapiSecretStore.IsEncrypted("dpapi:AAAA").Should().BeTrue();
    }

    [Fact]
    public void DecryptOrPassthrough_NullOrEmpty_ReturnsEmpty()
    {
        DpapiSecretStore.DecryptOrPassthrough(null).Should().BeEmpty();
        DpapiSecretStore.DecryptOrPassthrough(string.Empty).Should().BeEmpty();
    }

    [Fact]
    public void DecryptOrPassthrough_PlaintextValue_ReturnsAsIs()
    {
        const string plaintext = "my-api-key";
        DpapiSecretStore.DecryptOrPassthrough(plaintext).Should().Be(plaintext);
    }

    [Fact]
    public void DecryptOrPassthrough_EncryptedValue_Decrypts()
    {
        const string secret = "decryptable-secret";
        var encrypted = DpapiSecretStore.Encrypt(secret);

        DpapiSecretStore.DecryptOrPassthrough(encrypted).Should().Be(secret);
    }

    [Fact]
    public void Decrypt_WithoutPrefix_ThrowsArgumentException()
    {
        var act = () => DpapiSecretStore.Decrypt("not-encrypted-value");
        act.Should().Throw<ArgumentException>().WithParameterName("ciphertext");
    }

    [Fact]
    public void Encrypt_UnicodeContent_RoundTrips()
    {
        const string secret = "p@$$w0rd-with-\u00e9m\u00f8j\u00ed-\ud83d\udd11";
        var encrypted = DpapiSecretStore.Encrypt(secret);
        DpapiSecretStore.Decrypt(encrypted).Should().Be(secret);
    }
}
