namespace NesiaDownloader.Models;

public sealed class YouTubePlaylistItem
{
    public int Index { get; set; }
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string Duration { get; set; } = string.Empty;
    public string ThumbnailUrl { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public bool IsSelected { get; set; } = true;
}

public sealed class YouTubePlaylistMetadata
{
    public string Id { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public PlatformType Platform { get; set; } = PlatformType.YouTube; // YouTube or YouTubeMusic
    public string Title { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string ThumbnailUrl { get; set; } = string.Empty;
    public int TotalCount => Items.Count;
    public List<YouTubePlaylistItem> Items { get; set; } = [];
}
