using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using NesiaDownloader.Models;

namespace NesiaDownloader.Services;

public interface IYouTubeScraperEngine
{
    Task<MediaMetadata?> ExtractMetadataAsync(string url, PlatformType platform, CancellationToken ct = default);
    Task<YouTubePlaylistMetadata?> ExtractPlaylistMetadataAsync(string url, PlatformType platform, CancellationToken ct = default);
}

public sealed class YouTubeScraperEngine : IYouTubeScraperEngine
{
    private static readonly HttpClient SharedClient;

    static YouTubeScraperEngine()
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(15),
            AutomaticDecompression = DecompressionMethods.All,
            AllowAutoRedirect = true,
            ConnectTimeout = TimeSpan.FromSeconds(6)
        };

        SharedClient = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(10)
        };
        SharedClient.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36");
        SharedClient.DefaultRequestHeaders.Add("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,application/json,*/*;q=0.8");
        SharedClient.DefaultRequestHeaders.Add("Accept-Language", "id-ID,id;q=0.9,en-US;q=0.8,en;q=0.7");
    }

    public async Task<MediaMetadata?> ExtractMetadataAsync(string url, PlatformType platform, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var trimmed = url.Trim();

        var videoId = ExtractVideoId(trimmed);
        if (string.IsNullOrWhiteSpace(videoId)) return null;

        // 1. Ekstraksi Primer Cepat via In-Process C# (~150-300ms)
        try
        {
            var meta = await ExtractInProcessAsync(videoId, trimmed, platform, ct);
            if (meta != null && !string.IsNullOrWhiteSpace(meta.Title))
            {
                return meta;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[YouTubeScraperEngine] In-process notice: {ex.Message}");
        }

        return null;
    }

    public Task<YouTubePlaylistMetadata?> ExtractPlaylistMetadataAsync(string url, PlatformType platform, CancellationToken ct = default)
    {
        // Untuk playlist yang kompleks, kembalikan null agar ditangani oleh yt-dlp flat-playlist yang telah dioptimasi
        return Task.FromResult<YouTubePlaylistMetadata?>(null);
    }

    public static string? ExtractVideoId(string url)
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

    private static async Task<MediaMetadata?> ExtractInProcessAsync(string videoId, string originalUrl, PlatformType platform, CancellationToken ct)
    {
        // 1. Dapatkan metadata dasar via oEmbed (~100-150ms)
        string? oEmbedTitle = null;
        string? oEmbedAuthor = null;
        string? oEmbedThumb = null;

        try
        {
            var oEmbedUrl = $"https://www.youtube.com/oembed?url=https://www.youtube.com/watch?v={videoId}&format=json";
            using var req = new HttpRequestMessage(HttpMethod.Get, oEmbedUrl);
            using var resp = await SharedClient.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct);
            if (resp.IsSuccessStatusCode)
            {
                var oEmbedJson = await resp.Content.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(oEmbedJson);
                var root = doc.RootElement;
                if (root.TryGetProperty("title", out var tp)) oEmbedTitle = tp.GetString();
                if (root.TryGetProperty("author_name", out var ap)) oEmbedAuthor = ap.GetString();
                if (root.TryGetProperty("thumbnail_url", out var thp)) oEmbedThumb = thp.GetString();
            }
        }
        catch { }

        // 2. Dapatkan durasi dan detail mendalam via Halaman HTML YouTube (~150-250ms)
        string watchPageUrl = platform == PlatformType.YouTubeMusic 
            ? $"https://music.youtube.com/watch?v={videoId}" 
            : $"https://www.youtube.com/watch?v={videoId}";

        string? pageHtml = null;
        try
        {
            using var pageReq = new HttpRequestMessage(HttpMethod.Get, watchPageUrl);
            pageReq.Headers.Add("Cookie", "SOCS=CAESEwgDEgk2OTQ0NTYwNTkaAmVuIAEaBgiA_L20Bg"); // Bypass consent modal
            using var pageResp = await SharedClient.SendAsync(pageReq, HttpCompletionOption.ResponseContentRead, ct);
            if (pageResp.IsSuccessStatusCode)
            {
                pageHtml = await pageResp.Content.ReadAsStringAsync(ct);
            }
        }
        catch { }

        string title = oEmbedTitle ?? $"YouTube Video [{videoId}]";
        string author = oEmbedAuthor ?? "YouTube Creator";
        string durationStr = "--:--";
        string bestThumb = oEmbedThumb ?? $"https://i.ytimg.com/vi/{videoId}/hqdefault.jpg";
        string? albumName = null;
        bool hasSubtitles = false;
        var availableResolutions = new List<string>();

        if (!string.IsNullOrWhiteSpace(pageHtml))
        {
            // Parse ytInitialPlayerResponse
            var playerJson = ExtractInitialPlayerResponseJson(pageHtml);
            if (!string.IsNullOrWhiteSpace(playerJson))
            {
                try
                {
                    using var playerDoc = JsonDocument.Parse(playerJson);
                    var playerRoot = playerDoc.RootElement;

                    if (playerRoot.TryGetProperty("videoDetails", out var vd))
                    {
                        if (vd.TryGetProperty("title", out var pvt) && !string.IsNullOrWhiteSpace(pvt.GetString()))
                            title = pvt.GetString()!;

                        if (vd.TryGetProperty("author", out var pva) && !string.IsNullOrWhiteSpace(pva.GetString()))
                            author = pva.GetString()!;

                        if (vd.TryGetProperty("lengthSeconds", out var ls) && int.TryParse(ls.GetString(), out var durSec) && durSec > 0)
                        {
                            var ts = TimeSpan.FromSeconds(durSec);
                            durationStr = ts.TotalHours >= 1 
                                ? ts.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) 
                                : ts.ToString(@"m\:ss", CultureInfo.InvariantCulture);
                        }

                        // Thumbnail
                        if (vd.TryGetProperty("thumbnail", out var thObj) && thObj.TryGetProperty("thumbnails", out var thArray) && thArray.ValueKind == JsonValueKind.Array)
                        {
                            int maxArea = 0;
                            foreach (var item in thArray.EnumerateArray())
                            {
                                var tu = item.TryGetProperty("url", out var up) ? up.GetString() : null;
                                if (string.IsNullOrEmpty(tu)) continue;
                                if (tu.Contains("maxresdefault", StringComparison.OrdinalIgnoreCase))
                                {
                                    bestThumb = tu;
                                    break;
                                }
                                int w = item.TryGetProperty("width", out var wp) && wp.TryGetInt32(out var wv) ? wv : 0;
                                int h = item.TryGetProperty("height", out var hp) && hp.TryGetInt32(out var hv) ? hv : 0;
                                if (w * h > maxArea)
                                {
                                    maxArea = w * h;
                                    bestThumb = tu;
                                }
                            }
                        }
                    }

                    // Captions / Subtitles
                    if (playerRoot.TryGetProperty("captions", out var caps) &&
                        caps.TryGetProperty("playerCaptionsTracklistRenderer", out var pctr) &&
                        pctr.TryGetProperty("captionTracks", out var ctArray) && ctArray.ValueKind == JsonValueKind.Array)
                    {
                        hasSubtitles = ctArray.GetArrayLength() > 0;
                    }

                    // Adaptive formats / Resolutions
                    if (playerRoot.TryGetProperty("streamingData", out var sd) &&
                        sd.TryGetProperty("adaptiveFormats", out var afArray) && afArray.ValueKind == JsonValueKind.Array)
                    {
                        var resSet = new HashSet<int>();
                        foreach (var fmt in afArray.EnumerateArray())
                        {
                            if (fmt.TryGetProperty("height", out var hp) && hp.TryGetInt32(out var h) && h >= 144)
                            {
                                resSet.Add(h);
                            }
                        }
                        if (resSet.Count > 0)
                        {
                            foreach (var h in resSet.OrderByDescending(x => x))
                            {
                                availableResolutions.Add($"{h}p");
                            }
                        }
                    }
                }
                catch { }
            }

            // Fallback durasi dari microformat jika videoDetails tidak ada
            if (durationStr == "--:--" && pageHtml.Contains("approxDurationMs"))
            {
                var durMatch = Regex.Match(pageHtml, @"""approxDurationMs"":""(\d+)""");
                if (durMatch.Success && long.TryParse(durMatch.Groups[1].Value, out var ms) && ms > 0)
                {
                    var ts = TimeSpan.FromMilliseconds(ms);
                    durationStr = ts.TotalHours >= 1 
                        ? ts.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) 
                        : ts.ToString(@"m\:ss", CultureInfo.InvariantCulture);
                }
            }
        }

        // Standardisasi thumbnail YouTube: jika bukan maxresdefault, coba maxresdefault
        if (platform == PlatformType.YouTube && !bestThumb.Contains("maxresdefault") && !bestThumb.Contains("hq720"))
        {
            bestThumb = $"https://i.ytimg.com/vi/{videoId}/maxresdefault.jpg";
        }

        // Peningkatan kualitas cover art YouTube Music (Square 1:1 HD)
        if (platform == PlatformType.YouTubeMusic)
        {
            if (bestThumb.Contains("lh3.googleusercontent.com"))
            {
                bestThumb = Regex.Replace(bestThumb, @"=w\d+-h\d+[^""\s]*", "=w1200-h1200-l90-rj");
            }
            // Bersihkan nama channel jika " - Topic"
            if (author.EndsWith(" - Topic", StringComparison.OrdinalIgnoreCase))
            {
                author = author[..^8].Trim();
            }
        }

        var isShorts = originalUrl.Contains("/shorts/") || (pageHtml != null && pageHtml.Contains("\"isShorts\":true"));
        var contentType = platform == PlatformType.YouTubeMusic ? "Lagu" : (isShorts ? "Shorts" : "Video");

        var meta = new MediaMetadata
        {
            Url = originalUrl,
            Platform = platform,
            Title = title,
            Author = author,
            Duration = durationStr != "--:--" ? durationStr : "",
            ThumbnailUrl = bestThumb,
            ContentType = contentType,
            Album = albumName,
            HasSubtitles = hasSubtitles,
            IncludeAlbumArt = true,
            WithoutWatermark = true
        };

        if (platform == PlatformType.YouTubeMusic)
        {
            meta.SelectedFormat = "MP3";
            meta.SelectedQuality = "320 kbps (Maksimal)";
            meta.AvailableOptions.Add(new MediaOption { Id = "original", Label = "Original (Bitrate Tertinggi)", Resolution = "Original" });
            meta.AvailableOptions.Add(new MediaOption { Id = "320k", Label = "320 kbps (Maksimal)", Resolution = "320k" });
            meta.AvailableOptions.Add(new MediaOption { Id = "256k", Label = "256 kbps (Tinggi)", Resolution = "256k" });
            meta.AvailableOptions.Add(new MediaOption { Id = "192k", Label = "192 kbps (Sedang)", Resolution = "192k" });
            meta.AvailableOptions.Add(new MediaOption { Id = "128k", Label = "128 kbps (Standar)", Resolution = "128k" });
        }
        else
        {
            meta.SelectedFormat = "Video";
            if (availableResolutions.Count > 0)
            {
                foreach (var res in availableResolutions)
                {
                    var label = res switch
                    {
                        "2160p" => "2160p 4K",
                        "1440p" => "1440p HD",
                        "1080p" => "1080p HD",
                        _ => res
                    };
                    meta.AvailableOptions.Add(new MediaOption { Id = res, Label = label, Resolution = res });
                }
            }
            else
            {
                meta.AvailableOptions.Add(new MediaOption { Id = "2160p", Label = "2160p 4K", Resolution = "2160p" });
                meta.AvailableOptions.Add(new MediaOption { Id = "1440p", Label = "1440p HD", Resolution = "1440p" });
                meta.AvailableOptions.Add(new MediaOption { Id = "1080p", Label = "1080p HD", Resolution = "1080p" });
                meta.AvailableOptions.Add(new MediaOption { Id = "720p", Label = "720p", Resolution = "720p" });
                meta.AvailableOptions.Add(new MediaOption { Id = "480p", Label = "480p", Resolution = "480p" });
                meta.AvailableOptions.Add(new MediaOption { Id = "360p", Label = "360p", Resolution = "360p" });
            }
            meta.SelectedQuality = meta.AvailableOptions.First().Label;
        }

        return meta;
    }

    private static string? ExtractInitialPlayerResponseJson(string html)
    {
        var match = Regex.Match(html, @"(?:ytInitialPlayerResponse\s*=\s*|var\s+ytInitialPlayerResponse\s*=\s*)({.+?});(?:var|<|\n)", RegexOptions.Singleline);
        if (match.Success)
        {
            return match.Groups[1].Value;
        }
        return null;
    }
}
