using System.Security.Cryptography;
using System.Text;

namespace NesiaDownloader.Services;

/// <summary>
/// Helper untuk mengenkripsi dan mendekripsi string rahasia (seperti session token)
/// menggunakan Windows Data Protection API (DPAPI) dengan scope CurrentUser.
/// Menjamin kredensial tersimpan aman di disk tanpa bisa disalin ke mesin lain.
/// </summary>
public static class DataProtectionHelper
{
    private const string Prefix = "enc:";

    /// <summary>
    /// Mengenkripsi teks biasa menjadi ciphertext dengan prefix 'enc:'.
    /// </summary>
    public static string Protect(string? plainText)
    {
        if (string.IsNullOrWhiteSpace(plainText))
        {
            return string.Empty;
        }

        // Jika sudah dalam bentuk terenkripsi, jangan dienkripsi ganda
        if (plainText.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return plainText;
        }

        try
        {
            var plainBytes = Encoding.UTF8.GetBytes(plainText);
            var cipherBytes = ProtectedData.Protect(
                plainBytes,
                optionalEntropy: null,
                scope: DataProtectionScope.CurrentUser);

            return Prefix + Convert.ToBase64String(cipherBytes);
        }
        catch
        {
            // Jika terjadi kegagalan enkripsi pada level OS, kembalikan string kosong demi keamanan
            return string.Empty;
        }
    }

    /// <summary>
    /// Mendekripsi ciphertext ber-prefix 'enc:' menjadi teks biasa.
    /// Jika teks tidak berawalan 'enc:', dianggap sebagai data teks biasa lama (kompatibilitas mundur).
    /// </summary>
    public static string Unprotect(string? cipherText)
    {
        if (string.IsNullOrWhiteSpace(cipherText))
        {
            return string.Empty;
        }

        // Kompatibilitas mundur: jika data lama belum terenkripsi, kembalikan langsung
        if (!cipherText.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return cipherText;
        }

        try
        {
            var base64 = cipherText[Prefix.Length..];
            var cipherBytes = Convert.FromBase64String(base64);
            var plainBytes = ProtectedData.Unprotect(
                cipherBytes,
                optionalEntropy: null,
                scope: DataProtectionScope.CurrentUser);

            return Encoding.UTF8.GetString(plainBytes);
        }
        catch
        {
            // Jika dekripsi gagal (misalnya file dipindah ke komputer/user lain), kembalikan string kosong
            return string.Empty;
        }
    }
}
