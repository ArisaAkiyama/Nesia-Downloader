using System.IO;
using System.Text;

namespace NesiaDownloader.Services;

public record FileVerificationResult(bool IsValid, string? ErrorMessage, long FileSizeBytes, string FormattedSize, string? ResolvedFilePath = null, int VerifiedFileCount = 1);

public interface IFileVerifierService
{
    FileVerificationResult VerifyFile(string? filePath, string? expectedExtension = null);
    FileVerificationResult VerifyBatch(IReadOnlyList<string> filePaths, string? expectedExtension = null);
}

public sealed class FileVerifierService : IFileVerifierService
{
    public FileVerificationResult VerifyFile(string? filePath, string? expectedExtension = null)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return new FileVerificationResult(false, "Jalur berkas kosong atau tidak ditentukan.", 0, "0 B");
        }

        if (!File.Exists(filePath))
        {
            return new FileVerificationResult(false, $"Berkas tidak ditemukan pada disk: '{Path.GetFileName(filePath)}'", 0, "0 B");
        }

        long length;
        try
        {
            var fi = new FileInfo(filePath);
            length = fi.Length;
        }
        catch (Exception ex)
        {
            return new FileVerificationResult(false, $"Gagal membaca informasi berkas: {ex.Message}", 0, "0 B");
        }

        if (length == 0)
        {
            return new FileVerificationResult(false, "Berkas korup atau berukuran kosong (0 byte).", 0, "0 B");
        }

        var formattedSize = FormatBytes(length);

        // Baca header sampel (maks 64 byte) untuk verifikasi container
        byte[] header = new byte[Math.Min(64, length)];
        try
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var read = fs.Read(header, 0, header.Length);
            if (read < 4)
            {
                return new FileVerificationResult(false, "Header berkas terlalu pendek untuk diverifikasi.", length, formattedSize);
            }
        }
        catch (Exception ex)
        {
            return new FileVerificationResult(false, $"Gagal membaca header berkas: {ex.Message}", length, formattedSize);
        }

        // Pengecekan payload error teks / HTML (misal respon 403 Forbidden atau 404 HTML tersimpan sebagai video)
        int offset = 0;
        if (header.Length >= 3 && header[0] == 0xEF && header[1] == 0xBB && header[2] == 0xBF)
        {
            offset = 3;
        }

        var headerStr = Encoding.UTF8.GetString(header, offset, header.Length - offset).TrimStart();
        if (headerStr.StartsWith("<!DOC", StringComparison.OrdinalIgnoreCase) ||
            headerStr.StartsWith("<html", StringComparison.OrdinalIgnoreCase) ||
            headerStr.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase) ||
            headerStr.StartsWith("<head", StringComparison.OrdinalIgnoreCase) ||
            headerStr.StartsWith("<body", StringComparison.OrdinalIgnoreCase) ||
            (headerStr.StartsWith("{") && (headerStr.Contains("\"error\"", StringComparison.OrdinalIgnoreCase) ||
                                          headerStr.Contains("\"message\"", StringComparison.OrdinalIgnoreCase) ||
                                          headerStr.Contains("\"status\"", StringComparison.OrdinalIgnoreCase) ||
                                          headerStr.Contains("\"fail\"", StringComparison.OrdinalIgnoreCase))))
        {
            return new FileVerificationResult(false, "Berkas bukan media valid (terdeteksi respon teks atau halaman error HTML dari server).", length, formattedSize);
        }

        var ext = (expectedExtension ?? Path.GetExtension(filePath)).TrimStart('.').ToLowerInvariant();
        string resolvedPath = filePath;

        // Verifikasi Magic Bytes spesifik berdasarkan ekstensi
        var headerValid = VerifyMagicBytes(header, ext);
        if (!headerValid)
        {
            var detected = DetectActualFormat(header);
            if (!string.IsNullOrEmpty(detected))
            {
                var curFileExt = Path.GetExtension(filePath).TrimStart('.').ToLowerInvariant();
                bool diskExtMatchesDetected =
                    string.Equals(curFileExt, detected, StringComparison.OrdinalIgnoreCase) ||
                    (IsImageFormat(curFileExt) && IsImageFormat(detected)) ||
                    (IsVideoFormat(curFileExt) && IsVideoFormat(detected)) ||
                    (IsAudioFormat(curFileExt) && IsAudioFormat(detected));

                // Terima jika format sebenarnya kompatibel dengan expectedExtension ATAU sudah sesuai dengan ekstensi berkas valid di disk (misal slide video .mp4 pada carousel foto)
                if (diskExtMatchesDetected ||
                    (IsImageFormat(ext) && IsImageFormat(detected)) ||
                    (IsVideoFormat(ext) && IsVideoFormat(detected)) ||
                    (IsAudioFormat(ext) && IsAudioFormat(detected)))
                {
                    headerValid = true;
                    ext = detected;

                    // Sesuaikan format berkas di disk jika ekstensi sebelumnya keliru
                    if (!string.Equals(curFileExt, detected, StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            var targetCorrectedPath = Path.ChangeExtension(filePath, "." + detected);
                            if (!File.Exists(targetCorrectedPath))
                            {
                                File.Move(filePath, targetCorrectedPath);
                                resolvedPath = targetCorrectedPath;
                            }
                            else
                            {
                                resolvedPath = targetCorrectedPath;
                            }
                        }
                        catch { }
                    }
                }
            }
        }

        if (!headerValid)
        {
            // Jika format tidak dikenal secara spesifik, asumsikan valid selama ukuran memadai (> 512 byte)
            if (ext != "mp4" && ext != "webm" && ext != "mkv" && ext != "mp3" && ext != "opus" && ext != "ogg" && ext != "m4a" && ext != "jpg" && ext != "jpeg" && ext != "png" && ext != "webp" && ext != "flac")
            {
                if (length < 256)
                {
                    return new FileVerificationResult(false, "Ukuran berkas tidak memadai untuk format media.", length, formattedSize, resolvedPath);
                }
            }
            else
            {
                return new FileVerificationResult(false, $"Integritas header kontainer tidak sesuai dengan format '{ext.ToUpperInvariant()}'.", length, formattedSize, resolvedPath);
            }
        }

        return new FileVerificationResult(true, null, length, formattedSize, resolvedPath);
    }

    public FileVerificationResult VerifyBatch(IReadOnlyList<string> filePaths, string? expectedExtension = null)
    {
        if (filePaths == null || filePaths.Count == 0)
        {
            return new FileVerificationResult(false, "Daftar berkas kosong atau tidak ditentukan.", 0, "0 B");
        }

        if (filePaths.Count == 1)
        {
            return VerifyFile(filePaths[0], expectedExtension);
        }

        long totalBytes = 0;
        string? primaryResolvedPath = null;
        int verifiedCount = 0;

        for (int i = 0; i < filePaths.Count; i++)
        {
            var p = filePaths[i];
            var fileExt = Path.GetExtension(p).TrimStart('.').ToLowerInvariant();
            var perFileExpected = (IsImageFormat(fileExt) || IsVideoFormat(fileExt) || IsAudioFormat(fileExt))
                ? fileExt
                : expectedExtension;
            var singleResult = VerifyFile(p, perFileExpected);
            if (!singleResult.IsValid)
            {
                return new FileVerificationResult(
                    false, 
                    $"Berkas ke-{i + 1} dari {filePaths.Count} ('{Path.GetFileName(p)}') tidak valid: {singleResult.ErrorMessage}", 
                    totalBytes, 
                    FormatBytes(totalBytes), 
                    primaryResolvedPath ?? p, 
                    verifiedCount
                );
            }

            if (i == 0)
            {
                primaryResolvedPath = singleResult.ResolvedFilePath ?? p;
            }

            totalBytes += singleResult.FileSizeBytes;
            verifiedCount++;
        }

        return new FileVerificationResult(
            true, 
            null, 
            totalBytes, 
            FormatBytes(totalBytes), 
            primaryResolvedPath ?? filePaths[0], 
            verifiedCount
        );
    }

    public static string? DetectActualFormat(byte[] h)
    {
        if (h == null || h.Length < 4) return null;
        if (ContainsAscii(h, "ftyp") || ContainsAscii(h, "moov")) return "mp4";
        if (h.Length >= 4 && h[0] == 0x1A && h[1] == 0x45 && h[2] == 0xDF && h[3] == 0xA3) return "webm";
        if ((h[0] == 'I' && h[1] == 'D' && h[2] == '3') || (h[0] == 0xFF && (h[1] & 0xFE) == 0xFA)) return "mp3";
        if (h.Length >= 4 && h[0] == 'O' && h[1] == 'g' && h[2] == 'g' && h[3] == 'S') return "opus";
        if (h.Length >= 4 && h[0] == 'f' && h[1] == 'L' && h[2] == 'a' && h[3] == 'C') return "flac";
        if (h.Length >= 3 && h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF) return "jpg";
        if (h.Length >= 8 && h[0] == 0x89 && h[1] == 'P' && h[2] == 'N' && h[3] == 'G') return "png";
        if (ContainsAscii(h, "RIFF") && ContainsAscii(h, "WEBP")) return "webp";
        if (h.Length >= 2 && h[0] == 'P' && h[1] == 'K') return "zip";
        return null;
    }

    public static bool IsImageFormat(string ext) =>
        ext is "jpg" or "jpeg" or "png" or "webp" or "gif" or "bmp";

    public static bool IsVideoFormat(string ext) =>
        ext is "mp4" or "m4v" or "mov" or "webm" or "mkv";

    public static bool IsAudioFormat(string ext) =>
        ext is "mp3" or "m4a" or "opus" or "ogg" or "flac" or "wav";

    private static bool VerifyMagicBytes(byte[] h, string ext)
    {
        if (h.Length < 4) return false;

        return ext switch
        {
            "mp4" or "m4v" or "mov" => ContainsAscii(h, "ftyp") || ContainsAscii(h, "moov"),
            "m4a" => ContainsAscii(h, "ftyp") || (h[4] == 'M' && h[5] == '4' && h[6] == 'A'),
            "webm" or "mkv" => h[0] == 0x1A && h[1] == 0x45 && h[2] == 0xDF && h[3] == 0xA3,
            "mp3" => (h[0] == 'I' && h[1] == 'D' && h[2] == '3') || (h[0] == 0xFF && (h[1] & 0xFE) == 0xFA),
            "opus" or "ogg" => h[0] == 'O' && h[1] == 'g' && h[2] == 'g' && h[3] == 'S',
            "flac" => h[0] == 'f' && h[1] == 'L' && h[2] == 'a' && h[3] == 'C',
            "jpg" or "jpeg" => h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF,
            "png" => h[0] == 0x89 && h[1] == 'P' && h[2] == 'N' && h[3] == 'G',
            "webp" => ContainsAscii(h, "RIFF") && ContainsAscii(h, "WEBP"),
            "zip" => h[0] == 'P' && h[1] == 'K',
            _ => true
        };
    }

    private static bool ContainsAscii(byte[] data, string text)
    {
        var needle = Encoding.ASCII.GetBytes(text);
        if (needle.Length > data.Length) return false;

        for (int i = 0; i <= data.Length - needle.Length; i++)
        {
            bool match = true;
            for (int j = 0; j < needle.Length; j++)
            {
                if (data[i + j] != needle[j])
                {
                    match = false;
                    break;
                }
            }
            if (match) return true;
        }

        return false;
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " KB";
        if (bytes < 1024 * 1024 * 1024) return (bytes / (1024.0 * 1024.0)).ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " MB";
        return (bytes / (1024.0 * 1024.0 * 1024.0)).ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " GB";
    }
}
