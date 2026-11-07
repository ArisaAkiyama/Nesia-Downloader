namespace NesiaDownloader.Models;

public sealed class MediaOption
{
    public string Id { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string Extension { get; set; } = "mp4";
    public string? Resolution { get; set; }
    public long? FileSizeBytes { get; set; }
    public bool IsAudioOnly { get; set; }
}

public sealed class CarouselMediaItem
{
    public int Index { get; set; }
    public string ThumbnailUrl { get; set; } = string.Empty;
    public string MediaUrl { get; set; } = string.Empty;
    public bool IsVideo { get; set; }
    public bool IsSelected { get; set; } = true;
}

public sealed class MediaMetadata
{
    public string Url { get; set; } = string.Empty;
    public PlatformType Platform { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string Duration { get; set; } = string.Empty;
    public string ThumbnailUrl { get; set; } = string.Empty;
    public string ContentType { get; set; } = "Postingan"; // Postingan | Reel | Story | Carousel
    public bool IsCarousel { get; set; }
    public List<CarouselMediaItem> CarouselItems { get; set; } = [];
    public List<MediaOption> AvailableOptions { get; set; } = [];
    public string SelectedFormat { get; set; } = "Video"; // Video | Hanya Audio | Foto
    public string SelectedQuality { get; set; } = "Terbaik"; // Terbaik | Sedang | Hemat data
    public bool WithoutWatermark { get; set; } = true;
    public bool IncludeSubtitles { get; set; } = false;
    public bool IncludeAlbumArt { get; set; } = true;
    public string? Album { get; set; }
    public bool HasSubtitles { get; set; }
    public string RawJson { get; set; } = string.Empty;
    public List<string> DirectDownloadUrls { get; set; } = [];
    public string? AudioUrl { get; set; }
}
