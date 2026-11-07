using System.Text.Json.Serialization;

namespace NesiaDownloader.Models;

public sealed class DownloadItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Url { get; set; } = string.Empty;
    public PlatformType Platform { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string ThumbnailUrl { get; set; } = string.Empty;
    public string FormatDescription { get; set; } = string.Empty; // e.g. "TikTok · MP4 · 1080p"
    public string Extension { get; set; } = "mp4";
    public double ProgressPercentage { get; set; } // 0 - 100

    [JsonIgnore]
    public string ProgressWidthCss => $"{Math.Clamp(ProgressPercentage, 0, 100).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}%";
    public string SpeedText { get; set; } = "0 KB/dtk";
    public string EtaText { get; set; } = "--";
    public string TotalSizeText { get; set; } = "--";
    public DownloadStatus Status { get; set; } = DownloadStatus.Waiting;
    public string? ErrorMessage { get; set; }
    public string? OutputFilePath { get; set; }
    public List<string> OutputFilePaths { get; set; } = [];
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? FinishedAt { get; set; }
    public List<string> DirectDownloadUrls { get; set; } = [];
    public bool IsCarousel { get; set; }
    public string SubCategory { get; set; } = string.Empty;
    public string? Album { get; set; }
    public bool IncludeSubtitles { get; set; }
    public bool IncludeAlbumArt { get; set; } = true;
    public bool IsVerified { get; set; } = false;
    public string? VerifiedSizeText { get; set; }

    [JsonIgnore]
    public CancellationTokenSource? Cts { get; set; }

    public string GetStatusText() => Status switch
    {
        DownloadStatus.Waiting => "Menunggu",
        DownloadStatus.Downloading => "Mengunduh",
        DownloadStatus.Paused => "Dijeda",
        DownloadStatus.Completed => "Selesai",
        DownloadStatus.Failed => "Gagal",
        _ => "Menunggu"
    };

    public string GetStatusColor() => Status switch
    {
        DownloadStatus.Downloading => "#0A6C8F", // Biru Laut
        DownloadStatus.Waiting => "#5B6B78",     // Abu Tinta
        DownloadStatus.Paused => "#D99A00",      // Kuning Pasir
        DownloadStatus.Completed => "#1E9E6A",   // Hijau Karang
        DownloadStatus.Failed => "#D64545",      // Merah Karang
        _ => "#5B6B78"
    };
}
