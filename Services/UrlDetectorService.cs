using System.Text.RegularExpressions;
using NesiaDownloader.Models;

namespace NesiaDownloader.Services;

public interface IUrlDetectorService
{
    PlatformType DetectPlatform(string url);
    PlatformType DetectPlatform(string url, PlatformType preferredPlatform);
    string GetPlatformName(PlatformType platform);
    string GetPlatformIcon(PlatformType platform);
    string GetPlatformSubtitle(PlatformType platform);
    bool IsInstagramProfileUrl(string url);
    bool IsInstagramStoryUrl(string url);
    string? ExtractInstagramUsername(string url);
    string? ExtractInstagramShortcode(string url);
    int? ExtractInstagramImageIndex(string url);
    bool IsTikTokProfileUrl(string url);
    bool IsTikTokStoryUrl(string url);
    string? ExtractTikTokUsername(string url);
    string? ExtractTikTokId(string url);
    bool IsXStatusUrl(string url);
    string? ExtractXStatusId(string url);
    string? ExtractXUsername(string url);
    bool IsYouTubePlaylistUrl(string url);
    bool IsYouTubeMusicPlaylistUrl(string url);
    string? ExtractYouTubePlaylistId(string url);
    string? ExtractYouTubeVideoId(string url);
    bool IsYouTubeShortsUrl(string url);
    bool IsYouTubeLiveUrl(string url);
    string CleanMediaUrl(string url);
}

public sealed partial class UrlDetectorService : IUrlDetectorService
{
    public bool IsTikTokProfileUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        var trimmed = url.Trim();

        // 1. Format langsung username: @khaby.lame
        if (trimmed.StartsWith('@') && !trimmed.Contains('/') && !trimmed.Contains(' '))
        {
            var handle = trimmed.TrimStart('@');
            return handle.Length >= 2 && Regex.IsMatch(handle, @"^[A-Za-z0-9_.-]+$");
        }

        if (!trimmed.Contains("tiktok.com", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Jika memiliki /video/, /photo/, /story/, atau /live/, ini adalah media tunggal atau siaran langsung, BUKAN profil
        if (Regex.IsMatch(trimmed, @"tiktok\.com/@[^/]+/(?:video|photo|story|live)/", RegexOptions.IgnoreCase))
        {
            return false;
        }

        // Jangan anggap shortlink sebagai profil
        if (Regex.IsMatch(trimmed, @"(?:vt|vm)\.tiktok\.com/", RegexOptions.IgnoreCase) || trimmed.Contains("tiktok.com/t/", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Cocokkan pola https://www.tiktok.com/@username
        var match = Regex.Match(trimmed, @"tiktok\.com/@([A-Za-z0-9_.-]+)", RegexOptions.IgnoreCase);
        if (match.Success)
        {
            var user = match.Groups[1].Value.ToLowerInvariant();
            return user is not "explore" and not "foryou" and not "live" and not "tag" and not "music" and not "about" and not "legal" and not "upload";
        }

        return false;
    }

    public bool IsTikTokStoryUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        var trimmed = url.Trim();
        if (!trimmed.Contains("tiktok.com", StringComparison.OrdinalIgnoreCase)) return false;
        return Regex.IsMatch(trimmed, @"tiktok\.com/@[^/]+/story/\d+", RegexOptions.IgnoreCase) ||
               trimmed.Contains("/story/", StringComparison.OrdinalIgnoreCase);
    }

    public string? ExtractTikTokUsername(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var trimmed = url.Trim();
        if (trimmed.StartsWith('@') && !trimmed.Contains('/'))
        {
            return trimmed.TrimStart('@').Trim();
        }

        var match = Regex.Match(trimmed, @"tiktok\.com/@([A-Za-z0-9_.-]+)", RegexOptions.IgnoreCase);
        if (match.Success)
        {
            return match.Groups[1].Value.Trim();
        }

        return null;
    }

    public string? ExtractTikTokId(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var match = Regex.Match(url.Trim(), @"/(?:video|photo|story)/(\d+)", RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value : null;
    }

    public bool IsXStatusUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        var trimmed = url.Trim();
        if (Regex.IsMatch(trimmed, @"^\d{5,25}$")) return true;
        return Regex.IsMatch(trimmed, @"(?:x\.com|twitter\.com|fixupx\.com|vxtwitter\.com|fxtwitter\.com)/(?:[^/]+/status(?:es)?|i/status)/(\d+)", RegexOptions.IgnoreCase);
    }

    public string? ExtractXStatusId(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var trimmed = url.Trim();
        if (Regex.IsMatch(trimmed, @"^\d{5,25}$")) return trimmed;
        var match = Regex.Match(trimmed, @"(?:status|statuses)/(\d+)", RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value : null;
    }

    public string? ExtractXUsername(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var trimmed = url.Trim();
        if (trimmed.StartsWith('@') && !trimmed.Contains('/')) return trimmed.TrimStart('@').Trim();
        var match = Regex.Match(trimmed, @"(?:x\.com|twitter\.com|fixupx\.com|vxtwitter\.com|fxtwitter\.com)/@?([A-Za-z0-9_]{1,15})(?:/|$)", RegexOptions.IgnoreCase);
        if (match.Success)
        {
            var user = match.Groups[1].Value.Trim();
            if (user is not "i" and not "home" and not "explore" and not "notifications" and not "messages" and not "settings" and not "status" and not "statuses")
            {
                return user;
            }
        }
        return null;
    }

    public bool IsInstagramProfileUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        var trimmed = url.Trim();

        // Jika memiliki format langsung username (@username)
        if (trimmed.StartsWith('@') && !trimmed.Contains('/') && !trimmed.Contains(' '))
        {
            var handle = trimmed.TrimStart('@');
            return handle.Length >= 2 && Regex.IsMatch(handle, @"^[A-Za-z0-9_.-]+$");
        }

        if (!trimmed.Contains("instagram.com", StringComparison.OrdinalIgnoreCase) && 
            !trimmed.Contains("instagr.am", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.Contains("ddinstagram.com", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.Contains("ig.me", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Tautan Stories tray user: /stories/username/ atau /stories/username (tanpa media ID di belakang)
        var withoutQuery = Regex.Replace(trimmed, @"\?.*$", "").Trim().TrimEnd('/');
        var mStoryTray = Regex.Match(withoutQuery, @"(?:instagram\.com|instagr\.am|ddinstagram\.com|ig\.me)/stories/([A-Za-z0-9_.-]+)$", RegexOptions.IgnoreCase);
        if (mStoryTray.Success)
        {
            var u = mStoryTray.Groups[1].Value.ToLowerInvariant();
            if (u is not "highlights" and not "p" and not "reel")
            {
                return true;
            }
        }

        // Jika merupakan postingan, reel, tv, share, atau stories tunggal dengan ID media, BUKAN profil
        if (Regex.IsMatch(trimmed, @"(?:instagram\.com|instagr\.am|ddinstagram\.com|ig\.me)/(?:p|reel|reels|tv|share|stories)/", RegexOptions.IgnoreCase))
        {
            return false;
        }

        var match = Regex.Match(trimmed, @"(?:instagram\.com|instagr\.am|ddinstagram\.com|ig\.me)/@?([A-Za-z0-9_.-]+)", RegexOptions.IgnoreCase);
        if (match.Success)
        {
            var user = match.Groups[1].Value.ToLowerInvariant();
            return user is not "p" and not "reel" and not "reels" and not "tv" and not "explore" and not "direct" 
                   and not "stories" and not "accounts" and not "about" and not "developer" and not "share"
                   and not "api" and not "graphql" and not "static" and not "legal" and not "help" and not "privacy"
                   and not "terms" and not "support" and not "download" and not "challenge";
        }

        return false;
    }

    public bool IsInstagramStoryUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        var trimmed = url.Trim();
        if (!trimmed.Contains("instagram.com", StringComparison.OrdinalIgnoreCase) && 
            !trimmed.Contains("instagr.am", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.Contains("ddinstagram.com", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return Regex.IsMatch(trimmed, @"(?:instagram\.com|instagr\.am|ddinstagram\.com)/stories/", RegexOptions.IgnoreCase);
    }

    public string? ExtractInstagramUsername(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var trimmed = url.Trim();
        if (trimmed.StartsWith('@') && !trimmed.Contains('/'))
        {
            return trimmed.TrimStart('@').Trim();
        }

        var mStoryTray = Regex.Match(trimmed, @"(?:instagram\.com|instagr\.am|ddinstagram\.com|ig\.me)/stories/([A-Za-z0-9_.-]+)", RegexOptions.IgnoreCase);
        if (mStoryTray.Success)
        {
            var u = mStoryTray.Groups[1].Value.Trim();
            if (!u.Equals("highlights", StringComparison.OrdinalIgnoreCase))
            {
                return u;
            }
        }

        if (IsInstagramProfileUrl(trimmed))
        {
            var match = Regex.Match(trimmed, @"(?:instagram\.com|instagr\.am|ddinstagram\.com|ig\.me)/@?([A-Za-z0-9_.-]+)", RegexOptions.IgnoreCase);
            if (match.Success)
            {
                var user = match.Groups[1].Value.Trim();
                if (user.Length >= 1) return user;
            }
        }

        return null;
    }

    public string? ExtractInstagramShortcode(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var trimmed = url.Trim();

        // 1. Standar: /p/ID, /reel/ID, /reels/ID, /tv/ID, /share/p/ID, /share/reel/ID, /share/ID
        var m = Regex.Match(trimmed, @"(?:/p/|/reel/|/reels/|/tv/|/share/p/|/share/reel/|/share/)([A-Za-z0-9_-]+)", RegexOptions.IgnoreCase);
        if (m.Success)
        {
            return m.Groups[1].Value;
        }

        // 2. Stories / Highlights: /stories/username/123456789/ atau /stories/highlights/123456789/
        var mStory = Regex.Match(trimmed, @"/stories/(?:highlights/|[^/]+/)([0-9A-Za-z_-]+)", RegexOptions.IgnoreCase);
        if (mStory.Success)
        {
            return mStory.Groups[1].Value;
        }

        return null;
    }

    public int? ExtractInstagramImageIndex(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var m = Regex.Match(url, @"[?&]img_index=(\d+)", RegexOptions.IgnoreCase);
        if (m.Success && int.TryParse(m.Groups[1].Value, out var idx) && idx > 0)
        {
            return idx;
        }

        return null;
    }

    public bool IsYouTubePlaylistUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        var trimmed = url.Trim();
        if (trimmed.Contains("music.youtube.com", StringComparison.OrdinalIgnoreCase))
            return false;

        if (!trimmed.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.Contains("youtu.be", StringComparison.OrdinalIgnoreCase))
            return false;

        var match = Regex.Match(trimmed, @"[?&]list=([A-Za-z0-9_-]+)", RegexOptions.IgnoreCase);
        if (!match.Success) return false;

        var listId = match.Groups[1].Value;

        // Disqualify personal/algorithmic radio queues:
        // LM = Liked Music, LL = Liked Videos, WL = Watch Later, RD* = Radio/Mix, UL* = User Uploads
        if (listId is "LM" or "LL" or "WL" ||
            listId.StartsWith("RD", StringComparison.OrdinalIgnoreCase) ||
            listId.StartsWith("UL", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Dedicated /playlist path is always a playlist
        if (trimmed.Contains("/playlist", StringComparison.OrdinalIgnoreCase))
            return true;

        // Watch URL: only treat as playlist if list starts with PL or OLAK
        return listId.StartsWith("PL", StringComparison.OrdinalIgnoreCase) ||
               listId.StartsWith("OLAK", StringComparison.OrdinalIgnoreCase);
    }

    public bool IsYouTubeMusicPlaylistUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        var trimmed = url.Trim();
        if (!trimmed.Contains("music.youtube.com", StringComparison.OrdinalIgnoreCase))
            return false;

        var match = Regex.Match(trimmed, @"[?&]list=([A-Za-z0-9_-]+)", RegexOptions.IgnoreCase);
        if (!match.Success)
        {
            return trimmed.Contains("/playlist", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.Contains("/album", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.Contains("/browse/MPREb_", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.Contains("/browse/OLAK", StringComparison.OrdinalIgnoreCase);
        }

        var listId = match.Groups[1].Value;

        // Disqualify personal/algorithmic radio queues (LM = Liked Music, RD* = Radio mixes, etc.)
        if (listId is "LM" or "LL" or "WL" ||
            listId.StartsWith("RD", StringComparison.OrdinalIgnoreCase) ||
            listId.StartsWith("UL", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Dedicated /playlist, /album, or /browse path is always a playlist
        if (trimmed.Contains("/playlist", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("/album", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("/browse/MPREb_", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("/browse/OLAK", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // For watch URLs, only consider it a playlist if list starts with PL or OLAK
        return listId.StartsWith("PL", StringComparison.OrdinalIgnoreCase) ||
               listId.StartsWith("OLAK", StringComparison.OrdinalIgnoreCase);
    }

    public string? ExtractYouTubePlaylistId(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var trimmed = url.Trim();

        var match = Regex.Match(trimmed, @"[?&]list=([A-Za-z0-9_-]+)", RegexOptions.IgnoreCase);
        if (match.Success)
        {
            var listId = match.Groups[1].Value;
            if (listId is "LM" or "LL" or "WL" ||
                listId.StartsWith("RD", StringComparison.OrdinalIgnoreCase) ||
                listId.StartsWith("UL", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            return listId;
        }

        var pathMatch = Regex.Match(trimmed, @"/(?:album|browse|playlist)/(MPREb_[A-Za-z0-9_-]+|OLAK[A-Za-z0-9_-]+|PL[A-Za-z0-9_-]+|[A-Za-z0-9_-]+)", RegexOptions.IgnoreCase);
        if (pathMatch.Success)
        {
            var id = pathMatch.Groups[1].Value;
            if (!string.IsNullOrWhiteSpace(id) && !id.Equals("playlist", StringComparison.OrdinalIgnoreCase) && !id.Equals("album", StringComparison.OrdinalIgnoreCase) && !id.Equals("browse", StringComparison.OrdinalIgnoreCase))
            {
                return id;
            }
        }

        return null;
    }

    public bool IsYouTubeShortsUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        var trimmed = url.Trim();
        return Regex.IsMatch(trimmed, @"(?:youtube\.com)/shorts/([A-Za-z0-9_-]{11})", RegexOptions.IgnoreCase);
    }

    public bool IsYouTubeLiveUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        var trimmed = url.Trim();
        return Regex.IsMatch(trimmed, @"(?:youtube\.com)/live/([A-Za-z0-9_-]{11})", RegexOptions.IgnoreCase);
    }

    public string? ExtractYouTubeVideoId(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var trimmed = url.Trim();

        if (Regex.IsMatch(trimmed, @"^[A-Za-z0-9_-]{11}$")) return trimmed;

        var vMatch = Regex.Match(trimmed, @"[?&]v=([A-Za-z0-9_-]{11})");
        if (vMatch.Success) return vMatch.Groups[1].Value;

        var shortMatch = Regex.Match(trimmed, @"youtu\.be/([A-Za-z0-9_-]{11})");
        if (shortMatch.Success) return shortMatch.Groups[1].Value;

        var shortsMatch = Regex.Match(trimmed, @"/shorts/([A-Za-z0-9_-]{11})");
        if (shortsMatch.Success) return shortsMatch.Groups[1].Value;

        var liveMatch = Regex.Match(trimmed, @"/live/([A-Za-z0-9_-]{11})");
        if (liveMatch.Success) return liveMatch.Groups[1].Value;

        var embedMatch = Regex.Match(trimmed, @"/embed/([A-Za-z0-9_-]{11})");
        if (embedMatch.Success) return embedMatch.Groups[1].Value;

        return null;
    }

    public string CleanMediaUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return url;
        var trimmed = url.Trim();

        // 1. YouTube & YouTube Music Cleaning
        if (trimmed.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("youtu.be", StringComparison.OrdinalIgnoreCase))
        {
            bool isMusic = trimmed.Contains("music.youtube.com", StringComparison.OrdinalIgnoreCase);
            var hostPrefix = isMusic ? "https://music.youtube.com" : "https://www.youtube.com";

            // Case A: YouTube Shorts
            var shortsMatch = Regex.Match(trimmed, @"/shorts/([A-Za-z0-9_-]{11})");
            if (shortsMatch.Success)
            {
                return $"https://www.youtube.com/shorts/{shortsMatch.Groups[1].Value}";
            }

            // Case B: YouTube Live
            var liveMatch = Regex.Match(trimmed, @"/live/([A-Za-z0-9_-]{11})");
            if (liveMatch.Success)
            {
                return $"https://www.youtube.com/live/{liveMatch.Groups[1].Value}";
            }

            // Case C: YouTube Embed
            var embedMatch = Regex.Match(trimmed, @"/embed/([A-Za-z0-9_-]{11})");
            if (embedMatch.Success)
            {
                return $"https://www.youtube.com/watch?v={embedMatch.Groups[1].Value}";
            }

            // Case D: Short URL (youtu.be/ID)
            var shortMatch = Regex.Match(trimmed, @"youtu\.be/([A-Za-z0-9_-]{11})");
            if (shortMatch.Success)
            {
                var videoId = shortMatch.Groups[1].Value;
                var listMatch = Regex.Match(trimmed, @"[?&]list=([A-Za-z0-9_-]+)");
                if (listMatch.Success)
                {
                    var listId = listMatch.Groups[1].Value;
                    if (listId.StartsWith("PL", StringComparison.OrdinalIgnoreCase) || listId.StartsWith("OLAK", StringComparison.OrdinalIgnoreCase))
                    {
                        return $"https://www.youtube.com/watch?v={videoId}&list={listId}";
                    }
                }
                return isMusic ? $"https://music.youtube.com/watch?v={videoId}" : $"https://www.youtube.com/watch?v={videoId}";
            }

            // Case E: Standard Watch URL (watch?v=ID)
            var vMatch = Regex.Match(trimmed, @"[?&]v=([A-Za-z0-9_-]{11})");
            if (vMatch.Success)
            {
                var videoId = vMatch.Groups[1].Value;
                var listMatch = Regex.Match(trimmed, @"[?&]list=([A-Za-z0-9_-]+)");
                if (listMatch.Success)
                {
                    var listId = listMatch.Groups[1].Value;
                    if (listId.StartsWith("PL", StringComparison.OrdinalIgnoreCase) || listId.StartsWith("OLAK", StringComparison.OrdinalIgnoreCase))
                    {
                        return $"{hostPrefix}/watch?v={videoId}&list={listId}";
                    }
                }
                return $"{hostPrefix}/watch?v={videoId}";
            }

            // Case F: Dedicated Playlist URL
            var listOnlyMatch = Regex.Match(trimmed, @"[?&]list=([A-Za-z0-9_-]+)");
            if (listOnlyMatch.Success && trimmed.Contains("/playlist", StringComparison.OrdinalIgnoreCase))
            {
                return $"{hostPrefix}/playlist?list={listOnlyMatch.Groups[1].Value}";
            }

            // Case G: Dedicated Album / Browse URL
            var albumMatch = Regex.Match(trimmed, @"/(?:album|browse)/(MPREb_[A-Za-z0-9_-]+|OLAK[A-Za-z0-9_-]+)", RegexOptions.IgnoreCase);
            if (albumMatch.Success)
            {
                return $"https://music.youtube.com/browse/{albumMatch.Groups[1].Value}";
            }
        }

        // 2. Instagram Cleaning (Menghapus query pelacak panjang seperti ?utm_source=... & ?igsh=...)
        if (trimmed.Contains("instagram.com", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("instagr.am", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("ddinstagram.com", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("ig.me", StringComparison.OrdinalIgnoreCase))
        {
            // Jangan bersihkan jika merupakan tautan stories
            if (trimmed.Contains("/stories/", StringComparison.OrdinalIgnoreCase))
            {
                var qIdx = trimmed.IndexOf('?');
                var cleanStory = qIdx != -1 ? trimmed[..qIdx] : trimmed;
                cleanStory = cleanStory.Replace("http://", "https://")
                                       .Replace("ddinstagram.com", "instagram.com")
                                       .Replace("instagr.am", "instagram.com")
                                       .Replace("ig.me", "instagram.com");
                return cleanStory.TrimEnd('/') + "/";
            }

            var shortcode = ExtractInstagramShortcode(trimmed);
            if (!string.IsNullOrEmpty(shortcode))
            {
                bool isReel = trimmed.Contains("/reel", StringComparison.OrdinalIgnoreCase);
                var imgIndex = ExtractInstagramImageIndex(trimmed);
                var baseClean = isReel 
                    ? $"https://www.instagram.com/reel/{shortcode}/" 
                    : $"https://www.instagram.com/p/{shortcode}/";

                return imgIndex.HasValue ? $"{baseClean}?img_index={imgIndex.Value}" : baseClean;
            }

            var username = ExtractInstagramUsername(trimmed);
            if (!string.IsNullOrEmpty(username))
            {
                return $"https://www.instagram.com/{username}/";
            }
        }

        // 3. TikTok Cleaning (Menghapus parameter pelacak seperti ?is_from_webapp=1&sender=...)
        if (trimmed.Contains("tiktok.com", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("douyin.com", StringComparison.OrdinalIgnoreCase))
        {
            // Case 3a: Postingan Video, Foto, atau Story: https://www.tiktok.com/@user/(video|photo|story)/ID
            var ttMediaMatch = Regex.Match(trimmed, @"(https?://(?:www\.)?tiktok\.com/@[^/]+/(?:photo|video|story)/\d+)", RegexOptions.IgnoreCase);
            if (ttMediaMatch.Success)
            {
                return ttMediaMatch.Groups[1].Value;
            }

            // Case 3b: Short URL: https://vt.tiktok.com/ZS.../ atau https://vm.tiktok.com/ZM.../ atau https://www.tiktok.com/t/ZT.../
            var ttShortMatch = Regex.Match(trimmed, @"(https?://(?:vt|vm)\.tiktok\.com/[A-Za-z0-9_-]+|https?://(?:www\.)?tiktok\.com/t/[A-Za-z0-9_-]+)", RegexOptions.IgnoreCase);
            if (ttShortMatch.Success)
            {
                var cleanShort = ttShortMatch.Groups[1].Value.TrimEnd('/');
                return cleanShort + "/";
            }

            // Case 3c: Profil Akun: https://www.tiktok.com/@username?_r=1&_t=8a...
            if (IsTikTokProfileUrl(trimmed))
            {
                var ttUser = ExtractTikTokUsername(trimmed);
                if (!string.IsNullOrEmpty(ttUser))
                {
                    return $"https://www.tiktok.com/@{ttUser}/";
                }
            }

            // Case 3d: Format TikTok / Douyin lainnya yang memiliki query parameter
            var qIdx = trimmed.IndexOf('?');
            if (qIdx != -1)
            {
                return trimmed[..qIdx];
            }
        }

        // 4. X / Twitter Cleaning (Menghapus query pelacak seperti ?s=20&t=... & ?ref_src=...)
        if (trimmed.Contains("x.com", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("twitter.com", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("fixupx.com", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("vxtwitter.com", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("fxtwitter.com", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("t.co", StringComparison.OrdinalIgnoreCase))
        {
            // Case 4a: Status cuitan standar (x.com/user/status/ID atau twitter.com/user/status/ID)
            var xMatch = Regex.Match(trimmed, @"(?:https?://)?(?:www\.|mobile\.)?(?:x\.com|twitter\.com|fixupx\.com|vxtwitter\.com|fxtwitter\.com)/([^/]+)/status(?:es)?/(\d+)", RegexOptions.IgnoreCase);
            if (xMatch.Success)
            {
                var user = xMatch.Groups[1].Value;
                var id = xMatch.Groups[2].Value;
                return $"https://x.com/{user}/status/{id}";
            }

            // Case 4b: /i/status/ID
            var xIMatch = Regex.Match(trimmed, @"(?:https?://)?(?:www\.|mobile\.)?(?:x\.com|twitter\.com|fixupx\.com|vxtwitter\.com|fxtwitter\.com)/i/status/(\d+)", RegexOptions.IgnoreCase);
            if (xIMatch.Success)
            {
                var id = xIMatch.Groups[1].Value;
                return $"https://x.com/i/status/{id}";
            }

            // Case 4c: t.co link (buang parameter query jika ada)
            if (trimmed.Contains("t.co/", StringComparison.OrdinalIgnoreCase))
            {
                var qIdx = trimmed.IndexOf('?');
                return qIdx != -1 ? trimmed[..qIdx] : trimmed;
            }

            // Case 4d: Profil pengguna x.com/username
            var xUserMatch = Regex.Match(trimmed, @"(?:https?://)?(?:www\.|mobile\.)?(?:x\.com|twitter\.com)/@?([A-Za-z0-9_]{1,15})(?:[/?#]|$)", RegexOptions.IgnoreCase);
            if (xUserMatch.Success)
            {
                var user = xUserMatch.Groups[1].Value;
                if (user is not "home" and not "explore" and not "notifications" and not "messages" and not "settings" and not "i")
                {
                    return $"https://x.com/{user}";
                }
            }

            var qIdxX = trimmed.IndexOf('?');
            if (qIdxX != -1)
            {
                return trimmed[..qIdxX];
            }
        }

        return trimmed;
    }

    public PlatformType DetectPlatform(string url) => DetectPlatform(url, PlatformType.Unknown);

    public PlatformType DetectPlatform(string url, PlatformType preferredPlatform)
    {
        if (string.IsNullOrWhiteSpace(url))
            return PlatformType.Unknown;

        var trimmed = url.Trim();

        // 1. YouTube Music must be checked before general YouTube
        if (trimmed.Contains("music.youtube.com", StringComparison.OrdinalIgnoreCase))
            return PlatformType.YouTubeMusic;

        // 2. YouTube (youtube.com, youtu.be)
        if (trimmed.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("youtu.be", StringComparison.OrdinalIgnoreCase))
            return PlatformType.YouTube;

        // 3. Instagram (instagram.com, instagr.am, ddinstagram.com, ig.me)
        if (trimmed.Contains("instagram.com", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("instagr.am", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("ddinstagram.com", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("ig.me", StringComparison.OrdinalIgnoreCase))
            return PlatformType.Instagram;

        // 4. TikTok (tiktok.com, vm.tiktok.com, vt.tiktok.com, douyin.com)
        if (trimmed.Contains("tiktok.com", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("douyin.com", StringComparison.OrdinalIgnoreCase))
            return PlatformType.TikTok;

        // 4b. Format username langsung (@username)
        if (trimmed.StartsWith('@') && !trimmed.Contains('/') && !trimmed.Contains(' ') && trimmed.Length >= 2)
        {
            if (preferredPlatform == PlatformType.Instagram)
                return PlatformType.Instagram;

            return PlatformType.TikTok;
        }

        // 5. X / Twitter (x.com, twitter.com, fixupx.com, vxtwitter.com, fxtwitter.com, twimg.com, t.co)
        if (trimmed.Contains("x.com", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("twitter.com", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("fixupx.com", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("vxtwitter.com", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("fxtwitter.com", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("twimg.com", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("t.co", StringComparison.OrdinalIgnoreCase))
            return PlatformType.X;

        return PlatformType.Unknown;
    }

    public string GetPlatformName(PlatformType platform) => platform switch
    {
        PlatformType.Instagram => "Instagram",
        PlatformType.TikTok => "TikTok",
        PlatformType.X => "X (Twitter)",
        PlatformType.YouTubeMusic => "YouTube Music",
        PlatformType.YouTube => "YouTube",
        _ => "Tidak Diketahui"
    };

    public string GetPlatformIcon(PlatformType platform) => platform switch
    {
        PlatformType.Instagram => "photo_camera",
        PlatformType.TikTok => "music_note",
        PlatformType.X => "tag",
        PlatformType.YouTubeMusic => "library_music",
        PlatformType.YouTube => "smart_display",
        _ => "link"
    };

    public string GetPlatformSubtitle(PlatformType platform) => platform switch
    {
        PlatformType.Instagram => "Postingan, Reel, dan Story publik.",
        PlatformType.TikTok => "Video, audio, dan slide TikTok tanpa watermark.",
        PlatformType.X => "Video, GIF, dan foto dari cuitan publik.",
        PlatformType.YouTubeMusic => "Unduh lagu dan album audio berkualitas tinggi.",
        PlatformType.YouTube => "Video, audio, Shorts, dan playlist hingga 4K.",
        _ => "Tempel tautan untuk mengunduh media."
    };
}
