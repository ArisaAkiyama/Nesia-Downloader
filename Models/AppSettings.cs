using System.IO;

namespace NesiaDownloader.Models;

public sealed class AppSettings
{
    public string DownloadFolderPath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), 
        "Downloads", 
        "Nesia Downloader");

    public int MaxConcurrentDownloads { get; set; } = 3;

    public string DefaultQuality { get; set; } = "Terbaik"; // Terbaik, Sedang, Hemat data

    public bool AutoDetectClipboard { get; set; } = true;

    public bool ShowNotifications { get; set; } = true;

    public string ThemeMode { get; set; } = "light"; // light | dark | system

    public bool SidebarCollapsed { get; set; } = false;

    public string InstagramSessionId { get; set; } = string.Empty;

    public string TikTokSessionId { get; set; } = string.Empty;

    public string XAuthToken { get; set; } = string.Empty;

    public string XUsername { get; set; } = string.Empty;
}

public sealed class HistoryRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = string.Empty;
    public string? Author { get; set; }
    public string? SubCategory { get; set; }
    public PlatformType Platform { get; set; }
    public string Format { get; set; } = "MP4";
    public string FileSize { get; set; } = string.Empty;
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public bool IsSuccess { get; set; } = true;
    public bool IsVerified { get; set; } = false;
    public string? ErrorMessage { get; set; }
    public string? FilePath { get; set; }
    public string SourceUrl { get; set; } = string.Empty;
    public string ThumbnailUrl { get; set; } = string.Empty;
}
