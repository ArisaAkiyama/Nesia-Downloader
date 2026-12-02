namespace NesiaDownloader.Models;

public enum ProfileMediaCategory
{
    Foto,
    Reels,
    Story,
    Highlight
}

public sealed class ProfileMediaItem
{
    public string Id { get; set; } = string.Empty;
    public string Shortcode { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string ThumbnailUrl { get; set; } = string.Empty;
    public string MediaUrl { get; set; } = string.Empty;
    public ProfileMediaCategory Category { get; set; } = ProfileMediaCategory.Foto;
    public string CategoryName => Category switch
    {
        ProfileMediaCategory.Foto => "Foto",
        ProfileMediaCategory.Reels => "Reels",
        ProfileMediaCategory.Story => "Story",
        ProfileMediaCategory.Highlight => "Highlight",
        _ => "Foto"
    };
    public bool IsVideo { get; set; }
    public bool IsCarousel { get; set; }
    public int CarouselCount { get; set; } = 1;
    public List<string> CarouselUrls { get; set; } = [];
    public bool IsSelected { get; set; } = true;
    public DateTime? CreatedAt { get; set; }
    public string? AlbumTitle { get; set; }
    public string? AlbumId { get; set; }
}

public sealed class InstagramProfileMetadata
{
    public string Username { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Biography { get; set; } = string.Empty;
    public string ProfilePicUrl { get; set; } = string.Empty;
    public int FollowersCount { get; set; }
    public int FollowingCount { get; set; }
    public int PostsCount { get; set; }
    public bool IsPrivate { get; set; }
    public bool HasStoriesOrHighlightsAccess { get; set; }
    public string? NextCursor { get; set; }
    public bool HasMore { get; set; }
    public List<string> PendingHighlightIds { get; set; } = [];
    public Dictionary<string, string> HighlightTitles { get; set; } = [];
    public List<ProfileMediaItem> Items { get; set; } = [];
}
