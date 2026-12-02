namespace NesiaDownloader.Models;

public sealed class TikTokProfileMetadata
{
    public string Username { get; set; } = string.Empty;
    public string Nickname { get; set; } = string.Empty;
    public string Biography { get; set; } = string.Empty;
    public string AvatarUrl { get; set; } = string.Empty;
    public string SecUid { get; set; } = string.Empty;
    public string AuthorId { get; set; } = string.Empty;
    public long FollowersCount { get; set; }
    public long FollowingCount { get; set; }
    public long LikesCount { get; set; }
    public int VideoCount { get; set; }
    public bool IsVerified { get; set; }
    public bool IsPrivate { get; set; }
    public bool HasStoriesOrPinnedAccess { get; set; }
    public bool StoriesLoaded { get; set; }
    public string NextCursor { get; set; } = string.Empty;
    public bool HasMore { get; set; } = true;
    public List<ProfileMediaItem> Items { get; set; } = [];
}
