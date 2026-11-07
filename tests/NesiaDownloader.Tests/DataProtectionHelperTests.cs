using FluentAssertions;
using NesiaDownloader.Services;
using Xunit;

namespace NesiaDownloader.Tests;

public class DataProtectionHelperTests
{
    [Fact]
    public void Protect_WithValidPlainText_ReturnsEncryptedStringWithPrefix()
    {
        // Arrange
        const string plainText = "sessionid_123456_abcdef";

        // Act
        var encrypted = DataProtectionHelper.Protect(plainText);

        // Assert
        encrypted.Should().NotBeNullOrWhiteSpace();
        encrypted.Should().StartWith("enc:");
        encrypted.Should().NotBe(plainText);
    }

    [Fact]
    public void Unprotect_WithProtectedString_ReturnsOriginalPlainText()
    {
        // Arrange
        const string originalToken = "x_auth_token_998877665544332211";
        var encrypted = DataProtectionHelper.Protect(originalToken);

        // Act
        var decrypted = DataProtectionHelper.Unprotect(encrypted);

        // Assert
        decrypted.Should().Be(originalToken);
    }

    [Fact]
    public void Protect_WhenAlreadyProtected_DoesNotDoubleEncrypt()
    {
        // Arrange
        const string alreadyEncrypted = "enc:AQAAANCMnd8BFdERjHoAwE";

        // Act
        var result = DataProtectionHelper.Protect(alreadyEncrypted);

        // Assert
        result.Should().Be(alreadyEncrypted);
    }

    [Fact]
    public void Unprotect_WithLegacyPlainText_ReturnsOriginalText()
    {
        // Arrange
        const string legacyPlainToken = "old_unencrypted_session_cookie";

        // Act
        var result = DataProtectionHelper.Unprotect(legacyPlainToken);

        // Assert
        result.Should().Be(legacyPlainToken);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Protect_WithNullOrWhitespace_ReturnsEmptyString(string? input)
    {
        // Act
        var result = DataProtectionHelper.Protect(input);

        // Assert
        result.Should().BeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Unprotect_WithNullOrWhitespace_ReturnsEmptyString(string? input)
    {
        // Act
        var result = DataProtectionHelper.Unprotect(input);

        // Assert
        result.Should().BeEmpty();
    }

    [Fact]
    public void Unprotect_WithCorruptedBase64_ReturnsEmptyGracefully()
    {
        // Arrange
        const string malformed = "enc:THIS_IS_NOT_VALID_BASE64_!@#$%^&*()";

        // Act
        var result = DataProtectionHelper.Unprotect(malformed);

        // Assert
        result.Should().BeEmpty();
    }

    [Fact]
    public void Unprotect_WithInvalidDpapiPayload_ReturnsEmptyGracefully()
    {
        // Arrange (valid base64 but invalid DPAPI encrypted byte sequence)
        const string invalidDpapi = "enc:QUJDREVGR0hJSktMTU5PUFFSU1RVVldYWVo=";

        // Act
        var result = DataProtectionHelper.Unprotect(invalidDpapi);

        // Assert
        result.Should().BeEmpty();
    }
}
