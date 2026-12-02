using System.IO;
using System.Text;
using NesiaDownloader.Services;
using Xunit;

namespace NesiaDownloader.Tests;

public class FileVerifierTests : IDisposable
{
    private readonly string _tempDirectory;
    private readonly FileVerifierService _verifier;

    public FileVerifierTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "NesiaVerifierTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
        _verifier = new FileVerifierService();
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDirectory))
            {
                Directory.Delete(_tempDirectory, true);
            }
        }
        catch { }
    }

    private string CreateTempFile(string fileName, byte[] content)
    {
        var filePath = Path.Combine(_tempDirectory, fileName);
        File.WriteAllBytes(filePath, content);
        return filePath;
    }

    private string CreateTempFile(string fileName, string textContent)
    {
        var filePath = Path.Combine(_tempDirectory, fileName);
        File.WriteAllText(filePath, textContent, Encoding.UTF8);
        return filePath;
    }

    [Fact]
    public void VerifyFile_NonExistentFile_ReturnsInvalid()
    {
        var nonExistentPath = Path.Combine(_tempDirectory, "does_not_exist.mp4");
        var result = _verifier.VerifyFile(nonExistentPath);

        Assert.False(result.IsValid);
        Assert.Contains("tidak ditemukan", result.ErrorMessage);
        Assert.Equal(0, result.FileSizeBytes);
    }

    [Fact]
    public void VerifyFile_ZeroByteFile_ReturnsInvalid()
    {
        var filePath = CreateTempFile("empty.mp4", Array.Empty<byte>());
        var result = _verifier.VerifyFile(filePath);

        Assert.False(result.IsValid);
        Assert.Contains("0 byte", result.ErrorMessage);
        Assert.Equal(0, result.FileSizeBytes);
    }

    [Theory]
    [InlineData("<!DOCTYPE html><html><body>Error 404</body></html>")]
    [InlineData("<html><head><title>Access Denied</title></head></html>")]
    [InlineData("{\"error\": \"Unauthorized\", \"code\": 401}")]
    [InlineData("{\"status\": \"fail\", \"message\": \"Rate limited\"}")]
    public void VerifyFile_HtmlOrJsonErrorPayload_ReturnsInvalid(string errorText)
    {
        var filePath = CreateTempFile("fake_download.mp4", errorText);
        var result = _verifier.VerifyFile(filePath);

        Assert.False(result.IsValid);
        Assert.Contains("respon teks atau halaman error HTML", result.ErrorMessage);
    }

    [Fact]
    public void VerifyFile_ValidMp4_ReturnsValid()
    {
        // Standard MP4 box: length 0x18 (24), ftyp, brand isom
        var mp4Bytes = new byte[]
        {
            0x00, 0x00, 0x00, 0x18, // 4 bytes size
            0x66, 0x74, 0x79, 0x70, // 'ftyp'
            0x69, 0x73, 0x6F, 0x6D, // 'isom'
            0x00, 0x00, 0x02, 0x00, // minor version
            0x69, 0x73, 0x6F, 0x6D, 0x6D, 0x70, 0x34, 0x32 // compatible brands
        };
        var filePath = CreateTempFile("test_video.mp4", mp4Bytes);

        var result = _verifier.VerifyFile(filePath);

        Assert.True(result.IsValid);
        Assert.Null(result.ErrorMessage);
        Assert.Equal(mp4Bytes.Length, result.FileSizeBytes);
        Assert.Equal($"{mp4Bytes.Length} B", result.FormattedSize);
    }

    [Fact]
    public void VerifyFile_ValidWebm_ReturnsValid()
    {
        // EBML ID: 0x1A, 0x45, 0xDF, 0xA3
        var webmBytes = new byte[]
        {
            0x1A, 0x45, 0xDF, 0xA3, 0x9F, 0x42, 0x86, 0x81, 0x01, 0x42, 0xF7, 0x81, 0x01
        };
        var filePath = CreateTempFile("test_audio.webm", webmBytes);

        var result = _verifier.VerifyFile(filePath);

        Assert.True(result.IsValid);
        Assert.Null(result.ErrorMessage);
        Assert.Equal(webmBytes.Length, result.FileSizeBytes);
    }

    [Fact]
    public void VerifyFile_ValidMp3_WithId3Tag_ReturnsValid()
    {
        // ID3 header: 'I', 'D', '3', v3.0, flags=0, size synchsafe
        var mp3Bytes = new byte[]
        {
            0x49, 0x44, 0x33, 0x03, 0x00, 0x00, 0x00, 0x00, 0x00, 0x0A,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00
        };
        var filePath = CreateTempFile("song.mp3", mp3Bytes);

        var result = _verifier.VerifyFile(filePath);

        Assert.True(result.IsValid);
        Assert.Null(result.ErrorMessage);
        Assert.Equal(mp3Bytes.Length, result.FileSizeBytes);
    }

    [Fact]
    public void VerifyFile_ValidMp3_MpegSyncFrame_ReturnsValid()
    {
        // MPEG sync frame header: 0xFF, 0xFB (MPEG 1 Layer 3)
        var mp3Bytes = new byte[]
        {
            0xFF, 0xFB, 0x90, 0x64, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00
        };
        var filePath = CreateTempFile("song_stream.mp3", mp3Bytes);

        var result = _verifier.VerifyFile(filePath);

        Assert.True(result.IsValid);
        Assert.Null(result.ErrorMessage);
    }

    [Fact]
    public void VerifyFile_ValidOpusOrOgg_ReturnsValid()
    {
        // OggS magic: 'O', 'g', 'g', 'S'
        var oggBytes = new byte[]
        {
            0x4F, 0x67, 0x67, 0x53, 0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00
        };
        var filePath = CreateTempFile("audio.opus", oggBytes);

        var result = _verifier.VerifyFile(filePath);

        Assert.True(result.IsValid);
        Assert.Null(result.ErrorMessage);
    }

    [Fact]
    public void VerifyFile_ValidFlac_ReturnsValid()
    {
        // fLaC magic: 'f', 'L', 'a', 'C'
        var flacBytes = new byte[]
        {
            0x66, 0x4C, 0x61, 0x43, 0x00, 0x00, 0x00, 0x22
        };
        var filePath = CreateTempFile("lossless.flac", flacBytes);

        var result = _verifier.VerifyFile(filePath);

        Assert.True(result.IsValid);
        Assert.Null(result.ErrorMessage);
    }

    [Fact]
    public void VerifyFile_ValidJpeg_ReturnsValid()
    {
        // JPEG SOI & APP0 marker: FF D8 FF
        var jpegBytes = new byte[]
        {
            0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01
        };
        var filePath = CreateTempFile("photo.jpg", jpegBytes);

        var result = _verifier.VerifyFile(filePath);

        Assert.True(result.IsValid);
        Assert.Null(result.ErrorMessage);
    }

    [Fact]
    public void VerifyFile_ValidPng_ReturnsValid()
    {
        // PNG magic: 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A
        var pngBytes = new byte[]
        {
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52
        };
        var filePath = CreateTempFile("image.png", pngBytes);

        var result = _verifier.VerifyFile(filePath);

        Assert.True(result.IsValid);
        Assert.Null(result.ErrorMessage);
    }

    [Fact]
    public void VerifyFile_ValidWebp_ReturnsValid()
    {
        // RIFF .... WEBP
        var webpBytes = new byte[]
        {
            0x52, 0x49, 0x46, 0x46, 0x20, 0x00, 0x00, 0x00, 0x57, 0x45, 0x42, 0x50, 0x56, 0x50, 0x38, 0x20
        };
        var filePath = CreateTempFile("image.webp", webpBytes);

        var result = _verifier.VerifyFile(filePath);

        Assert.True(result.IsValid);
        Assert.Null(result.ErrorMessage);
    }

    [Fact]
    public void VerifyFile_CorruptedMagicBytes_ReturnsInvalid()
    {
        // Random junk bytes with .mp4 extension
        var junkBytes = new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A };
        var filePath = CreateTempFile("corrupted.mp4", junkBytes);

        var result = _verifier.VerifyFile(filePath);

        Assert.False(result.IsValid);
        Assert.Contains("Integritas header kontainer tidak sesuai", result.ErrorMessage);
    }

    [Fact]
    public void VerifyFile_WebpContentWithJpgExtension_AutoAdjustsFormatAndPasses()
    {
        // RIFF .... WEBP
        var webpBytes = new byte[]
        {
            0x52, 0x49, 0x46, 0x46, 0x20, 0x00, 0x00, 0x00, 0x57, 0x45, 0x42, 0x50, 0x56, 0x50, 0x38, 0x20,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00
        };
        var filePath = CreateTempFile("instagram_photo.jpg", webpBytes);

        var result = _verifier.VerifyFile(filePath, "jpg");

        Assert.True(result.IsValid);
        Assert.Null(result.ErrorMessage);
        Assert.NotNull(result.ResolvedFilePath);
        Assert.EndsWith(".webp", result.ResolvedFilePath);
        Assert.True(File.Exists(result.ResolvedFilePath));
    }

    [Fact]
    public void VerifyFile_PngContentWithJpgExtension_AutoAdjustsFormatAndPasses()
    {
        var pngBytes = new byte[]
        {
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52
        };
        var filePath = CreateTempFile("photo.jpg", pngBytes);

        var result = _verifier.VerifyFile(filePath, "jpg");

        Assert.True(result.IsValid);
        Assert.Null(result.ErrorMessage);
        Assert.NotNull(result.ResolvedFilePath);
        Assert.EndsWith(".png", result.ResolvedFilePath);
        Assert.True(File.Exists(result.ResolvedFilePath));
    }

    [Fact]
    public void VerifyFile_JpegContentWithWebpExtension_AutoAdjustsFormatAndPasses()
    {
        var jpegBytes = new byte[]
        {
            0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01
        };
        var filePath = CreateTempFile("image.webp", jpegBytes);

        var result = _verifier.VerifyFile(filePath, "webp");

        Assert.True(result.IsValid);
        Assert.Null(result.ErrorMessage);
        Assert.NotNull(result.ResolvedFilePath);
        Assert.EndsWith(".jpg", result.ResolvedFilePath);
        Assert.True(File.Exists(result.ResolvedFilePath));
    }

    [Fact]
    public void FormatBytes_FormatsUnitsCorrectly()
    {
        Assert.Equal("500 B", FileVerifierService.FormatBytes(500));
        Assert.Equal("1.5 KB", FileVerifierService.FormatBytes(1536));
        Assert.Equal("10.00 MB", FileVerifierService.FormatBytes(10 * 1024 * 1024));
        Assert.Equal("1.25 GB", FileVerifierService.FormatBytes((long)(1.25 * 1024 * 1024 * 1024)));
    }

    [Fact]
    public void VerifyBatch_MultipleValidFiles_ReturnsAccumulatedTotalBytesAndAccurateFormattedSize()
    {
        // 10 JPEG images, each 100 KB
        var filePaths = new List<string>();
        var sampleBytes = new byte[100 * 1024];
        sampleBytes[0] = 0xFF;
        sampleBytes[1] = 0xD8;
        sampleBytes[2] = 0xFF;
        sampleBytes[3] = 0xE0;

        for (int i = 1; i <= 10; i++)
        {
            filePaths.Add(CreateTempFile($"carousel_{i}.jpg", sampleBytes));
        }

        var result = _verifier.VerifyBatch(filePaths, "jpg");

        Assert.True(result.IsValid);
        Assert.Null(result.ErrorMessage);
        Assert.Equal(10, result.VerifiedFileCount);
        Assert.Equal(10 * 100 * 1024, result.FileSizeBytes); // ~1,000 KB = ~0.98 MB
        Assert.Equal(FileVerifierService.FormatBytes(10 * 100 * 1024), result.FormattedSize);
    }

    [Fact]
    public void VerifyBatch_MixedPhotoAndVideoCarousel_ReturnsValid()
    {
        var jpegBytes = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01 };
        var mp4Bytes = new byte[]
        {
            0x00, 0x00, 0x00, 0x18,
            0x66, 0x74, 0x79, 0x70,
            0x69, 0x73, 0x6F, 0x6D,
            0x00, 0x00, 0x02, 0x00,
            0x69, 0x73, 0x6F, 0x6D, 0x6D, 0x70, 0x34, 0x32
        };

        var files = new List<string>
        {
            CreateTempFile("post (1 dari 3).jpg", jpegBytes),
            CreateTempFile("post (2 dari 3).jpg", jpegBytes),
            CreateTempFile("post (3 dari 3).mp4", mp4Bytes)
        };

        var result = _verifier.VerifyBatch(files, "jpg");
        Assert.True(result.IsValid);
        Assert.Null(result.ErrorMessage);
        Assert.Equal(3, result.VerifiedFileCount);
    }

    [Fact]
    public void VerifyBatch_MixedCarouselWithCorruptedVideo_ReturnsInvalid()
    {
        var jpegBytes = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01 };
        var junkBytes = new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08 };

        var files = new List<string>
        {
            CreateTempFile("post (1 dari 2).jpg", jpegBytes),
            CreateTempFile("post (2 dari 2).mp4", junkBytes)
        };

        var result = _verifier.VerifyBatch(files, "jpg");
        Assert.False(result.IsValid);
        Assert.Contains("Berkas ke-2 dari 2", result.ErrorMessage);
    }

    [Fact]
    public void VerifyBatch_EmptyOrNullList_ReturnsInvalid()
    {
        var resultEmpty = _verifier.VerifyBatch(new List<string>());
        Assert.False(resultEmpty.IsValid);
        Assert.Equal(0, resultEmpty.FileSizeBytes);

        var resultNull = _verifier.VerifyBatch(null!);
        Assert.False(resultNull.IsValid);
    }
}
