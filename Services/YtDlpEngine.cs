using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CliWrap;
using NesiaDownloader.Models;

namespace NesiaDownloader.Services;

public interface IYtDlpEngine
{
    Task<MediaMetadata> GetMetadataAsync(string url, PlatformType platform, CancellationToken ct = default);
    Task<InstagramProfileMetadata> GetInstagramProfileMetadataAsync(string urlOrUsername, string? sessionId = null, CancellationToken ct = default);
    Task<(List<ProfileMediaItem> Items, string? NextCursor, bool HasMore)> GetMoreInstagramProfileItemsAsync(string urlOrUsername, string? userId, string nextCursor, string? sessionId = null, int count = 33, CancellationToken ct = default)
        => Task.FromResult((new List<ProfileMediaItem>(), (string?)null, false));
    Task<TikTokProfileMetadata> GetTikTokProfileMetadataAsync(string urlOrUsername, string? sessionId = null, CancellationToken ct = default);
    Task<List<ProfileMediaItem>> GetMoreTikTokProfileItemsAsync(string urlOrUsername, int startIndex, int count, string? secUid = null, string? sessionId = null, CancellationToken ct = default);
    Task<(List<ProfileMediaItem> Items, string NextCursor, bool HasMore)> LoadMoreTikTokProfileItemsAsync(
        string urlOrUsername,
        string? secUid,
        string? nextCursor,
        int startIndex,
        int count = 30,
        string? sessionId = null,
        CancellationToken ct = default)
        => Task.FromResult((new List<ProfileMediaItem>(), string.Empty, false));
    Task<List<ProfileMediaItem>> FetchTikTokStoriesAsync(string username, string authorId, string? sessionId = null, CancellationToken ct = default)
        => Task.FromResult(new List<ProfileMediaItem>());
    Task<MediaMetadata?> ResolveTikTokItemAsync(string url, CancellationToken ct = default)
        => Task.FromResult<MediaMetadata?>(null);
    IAsyncEnumerable<ProfileMediaItem> StreamTikTokProfileItemsAsync(string urlOrUsername, int startIndex, string? secUid = null, string? sessionId = null, int? maxCount = null, CancellationToken ct = default);
    Task<YouTubePlaylistMetadata> GetPlaylistMetadataAsync(string url, PlatformType platform, CancellationToken ct = default);
    Task<string?> DownloadAsync(DownloadItem item, Action<double, string, string, string> onProgress, CancellationToken ct = default);
}

public sealed partial class YtDlpEngine(
    IStorageService storageService, 
    IJsEngineService jsEngineService,
    ITikTokScraperEngine? tikTokScraperEngine = null,
    IXScraperEngine? xScraperEngine = null,
    IYouTubeScraperEngine? youTubeScraperEngine = null) : IYtDlpEngine
{
    private readonly ITikTokScraperEngine _tikTokScraperEngine = tikTokScraperEngine ?? new TikTokScraperEngine();
    private readonly IXScraperEngine _xScraperEngine = xScraperEngine ?? new XScraperEngine();
    private readonly IYouTubeScraperEngine _youTubeScraperEngine = youTubeScraperEngine ?? new YouTubeScraperEngine();

    private static readonly Regex ProgressRegex = new(
        @"\[download\]\s+(\d+(?:\.\d+)?)%\s+of\s+(?:~?\s*)?([^\s]+)\s+at\s+([^\s]+)\s+ETA\s+([^\s]+)",
        RegexOptions.Compiled);

    public async Task<MediaMetadata> GetMetadataAsync(string url, PlatformType platform, CancellationToken ct = default)
    {
        if (platform == PlatformType.Instagram)
        {
            var igMeta = await ExtractInstagramMetadataAsync(url, ct);
            if (igMeta is not null)
            {
                return igMeta;
            }
            throw new InvalidOperationException("Gagal mengambil informasi postingan Instagram. Konten mungkin bersifat Privat atau memerlukan login akun Instagram.");
        }
        else if (platform == PlatformType.X)
        {
            var xMeta = await ExtractXMetadataAsync(url, ct);
            if (xMeta is not null)
            {
                return xMeta;
            }
        }
        else if (platform == PlatformType.TikTok)
        {
            try
            {
                var ttMeta = await ExtractTikTokMetadataAsync(url, ct);
                if (ttMeta is not null)
                {
                    return ttMeta;
                }
            }
            catch (Exception) when (url.Contains("/photo/"))
            {
                throw;
            }

            if (url.Contains("/photo/"))
            {
                throw new InvalidOperationException("Gagal mengambil informasi foto/carousel TikTok. Pastikan postingan bersifat publik lalu coba lagi.");
            }
        }
        else if (platform == PlatformType.YouTube || platform == PlatformType.YouTubeMusic)
        {
            try
            {
                var ytMeta = await _youTubeScraperEngine.ExtractMetadataAsync(url, platform, ct);
                if (ytMeta != null && !string.IsNullOrWhiteSpace(ytMeta.Title))
                {
                    return ytMeta;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[YtDlpEngine] YouTubeScraperEngine in-process notice: {ex.Message}");
            }
        }

        var outputBuilder = new System.Text.StringBuilder();

        var ytdlpArgs = new List<string>
        {
            "--dump-single-json",
            "--no-warnings",
            "--no-playlist",
            "--skip-download",
            "--force-ipv4"
        };

        if (platform == PlatformType.YouTube || platform == PlatformType.YouTubeMusic)
        {
            ytdlpArgs.Add("--extractor-args");
            ytdlpArgs.Add("youtube:player_client=android");

            var ytCookies = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NesiaDownloader",
                "cookies_youtube.txt"
            );
            if (File.Exists(ytCookies))
            {
                ytdlpArgs.Add("--cookies");
                ytdlpArgs.Add(ytCookies);
            }
        }
        else if (platform == PlatformType.X)
        {
            var xCookies = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NesiaDownloader",
                "cookies_x.txt"
            );
            if (File.Exists(xCookies))
            {
                ytdlpArgs.Add("--cookies");
                ytdlpArgs.Add(xCookies);
            }
        }
        else if (platform == PlatformType.TikTok)
        {
            var ttCookies = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NesiaDownloader",
                "cookies_tiktok.txt"
            );
            if (File.Exists(ttCookies))
            {
                ytdlpArgs.Add("--cookies");
                ytdlpArgs.Add(ttCookies);
            }
        }

        ytdlpArgs.Add(url);

        var cmd = Cli.Wrap("yt-dlp")
            .WithArguments(ytdlpArgs)
            .WithStandardOutputPipe(PipeTarget.ToStringBuilder(outputBuilder))
            .WithValidation(CommandResultValidation.None);

        var result = await cmd.ExecuteAsync(ct);

        if (result.ExitCode != 0 || outputBuilder.Length == 0)
        {
            throw new InvalidOperationException("Gagal mengambil informasi tautan. Pastikan konten bersifat publik lalu coba lagi.");
        }

        var json = outputBuilder.ToString();
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var metadata = new MediaMetadata
        {
            Url = url,
            Platform = platform,
            RawJson = json
        };

        if (root.TryGetProperty("title", out var titleProp))
            metadata.Title = titleProp.GetString() ?? "Media Tanpa Judul";
        else
            metadata.Title = "Media " + platform;

        if (platform == PlatformType.TikTok && (metadata.Title.StartsWith("TikTok video by ", StringComparison.OrdinalIgnoreCase) || metadata.Title.EndsWith(" on TikTok", StringComparison.OrdinalIgnoreCase) || metadata.Title.StartsWith("TikTok video #", StringComparison.OrdinalIgnoreCase) || metadata.Title.StartsWith("TikTok oleh ", StringComparison.OrdinalIgnoreCase)))
        {
            if (root.TryGetProperty("description", out var descProp) && !string.IsNullOrWhiteSpace(descProp.GetString()))
            {
                var firstLine = descProp.GetString()!.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(firstLine))
                {
                    metadata.Title = firstLine.Length > 120 ? firstLine.Substring(0, 120) : firstLine;
                }
            }
        }

        if (root.TryGetProperty("artist", out var artistProp) && !string.IsNullOrWhiteSpace(artistProp.GetString()))
            metadata.Author = artistProp.GetString()!;
        else if (root.TryGetProperty("uploader", out var uploaderProp))
            metadata.Author = uploaderProp.GetString() ?? "";
        else if (root.TryGetProperty("channel", out var channelProp))
            metadata.Author = channelProp.GetString() ?? "";
        else if (root.TryGetProperty("uploader_id", out var idProp))
            metadata.Author = idProp.GetString() ?? "";

        if (root.TryGetProperty("album", out var albumProp))
            metadata.Album = albumProp.GetString();

        if (root.TryGetProperty("thumbnail", out var thumbProp))
            metadata.ThumbnailUrl = thumbProp.GetString() ?? "";

        // Pick highest resolution thumbnail available
        if (root.TryGetProperty("thumbnails", out var thumbsProp) && thumbsProp.ValueKind == JsonValueKind.Array)
        {
            string? bestThumb = null;
            int maxArea = 0;
            foreach (var th in thumbsProp.EnumerateArray())
            {
                var tu = th.TryGetProperty("url", out var tup) ? tup.GetString() : null;
                if (string.IsNullOrEmpty(tu)) continue;
                if (tu.Contains("maxresdefault", StringComparison.OrdinalIgnoreCase))
                {
                    bestThumb = tu;
                    break;
                }
                int w = th.TryGetProperty("width", out var wp) && wp.TryGetInt32(out var wv) ? wv : 0;
                int h = th.TryGetProperty("height", out var hp) && hp.TryGetInt32(out var hv) ? hv : 0;
                if (w * h > maxArea || bestThumb == null)
                {
                    maxArea = w * h;
                    bestThumb = tu;
                }
            }
            if (!string.IsNullOrEmpty(bestThumb))
            {
                metadata.ThumbnailUrl = bestThumb;
            }
        }

        // Subtitle availability detection (only for actual creator-provided manual subtitles)
        if (root.TryGetProperty("subtitles", out var subsProp) && subsProp.ValueKind == JsonValueKind.Object && subsProp.EnumerateObject().Any())
        {
            metadata.HasSubtitles = true;
        }

        if (root.TryGetProperty("duration", out var durProp) && durProp.TryGetDouble(out var durSec) && durSec > 0)
        {
            var ts = TimeSpan.FromSeconds(durSec);
            metadata.Duration = ts.TotalHours >= 1 
                ? ts.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) 
                : ts.ToString(@"m\:ss", CultureInfo.InvariantCulture);
        }

        // Check carousel / entries if Instagram or multi-photo
        if (root.TryGetProperty("entries", out var entriesProp) && entriesProp.ValueKind == JsonValueKind.Array)
        {
            metadata.IsCarousel = true;
            int idx = 1;
            foreach (var entry in entriesProp.EnumerateArray())
            {
                var entryThumb = entry.TryGetProperty("thumbnail", out var et) ? et.GetString() ?? "" : "";
                var entryUrl = entry.TryGetProperty("url", out var eu) ? eu.GetString() ?? "" : "";
                metadata.CarouselItems.Add(new CarouselMediaItem
                {
                    Index = idx++,
                    ThumbnailUrl = !string.IsNullOrEmpty(entryThumb) ? entryThumb : metadata.ThumbnailUrl,
                    MediaUrl = entryUrl,
                    IsVideo = entry.TryGetProperty("ext", out var ee) && ee.GetString() != "jpg"
                });
            }
        }

        // Extract available resolution options (filter out storyboards and non-video streams)
        var resolutions = new HashSet<string>();
        if (root.TryGetProperty("formats", out var formatsProp) && formatsProp.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in formatsProp.EnumerateArray())
            {
                var vcodec = f.TryGetProperty("vcodec", out var vc) ? vc.GetString() : null;
                var formatNote = f.TryGetProperty("format_note", out var fn) ? fn.GetString() : null;
                var ext = f.TryGetProperty("ext", out var ep) ? ep.GetString() : null;

                // Skip storyboards, audio-only formats, and non-video image mhtml containers
                if (string.Equals(vcodec, "none", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(formatNote, "storyboard", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(ext, "mhtml", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (f.TryGetProperty("height", out var hProp) && hProp.TryGetInt32(out var height) && height >= 144)
                {
                    resolutions.Add($"{height}p");
                }
            }
        }

        if (resolutions.Count > 0)
        {
            var ordered = resolutions
                .OrderByDescending(r => int.TryParse(r.TrimEnd('p'), out var v) ? v : 0)
                .ToList();

            foreach (var res in ordered)
            {
                metadata.AvailableOptions.Add(new MediaOption
                {
                    Id = res,
                    Label = res,
                    Resolution = res
                });
            }
        }
        else
        {
            metadata.AvailableOptions.Add(new MediaOption { Id = "2160p", Label = "2160p 4K", Resolution = "2160p" });
            metadata.AvailableOptions.Add(new MediaOption { Id = "1440p", Label = "1440p HD", Resolution = "1440p" });
            metadata.AvailableOptions.Add(new MediaOption { Id = "1080p", Label = "1080p HD", Resolution = "1080p" });
            metadata.AvailableOptions.Add(new MediaOption { Id = "720p", Label = "720p", Resolution = "720p" });
            metadata.AvailableOptions.Add(new MediaOption { Id = "480p", Label = "480p", Resolution = "480p" });
            metadata.AvailableOptions.Add(new MediaOption { Id = "360p", Label = "360p", Resolution = "360p" });
        }

        if (platform == PlatformType.YouTubeMusic)
        {
            metadata.ContentType = "Lagu";
            metadata.SelectedFormat = "MP3";
            metadata.SelectedQuality = "320 kbps (Maksimal)";
            metadata.AvailableOptions.Clear();
            metadata.AvailableOptions.Add(new MediaOption { Id = "original", Label = "Original (Bitrate Tertinggi)", Resolution = "Original" });
            metadata.AvailableOptions.Add(new MediaOption { Id = "320k", Label = "320 kbps (Maksimal)", Resolution = "320k" });
            metadata.AvailableOptions.Add(new MediaOption { Id = "256k", Label = "256 kbps (Tinggi)", Resolution = "256k" });
            metadata.AvailableOptions.Add(new MediaOption { Id = "192k", Label = "192 kbps (Sedang)", Resolution = "192k" });
            metadata.AvailableOptions.Add(new MediaOption { Id = "128k", Label = "128 kbps (Standar)", Resolution = "128k" });
        }
        else if (platform == PlatformType.YouTube)
        {
            metadata.ContentType = "Video";
            metadata.SelectedFormat = "Video";
            if (metadata.AvailableOptions.Count > 0)
            {
                foreach (var opt in metadata.AvailableOptions)
                {
                    var h = opt.Resolution?.TrimEnd('p') ?? "";
                    if (h == "2160") opt.Label = "2160p 4K";
                    else if (h == "1440") opt.Label = "1440p HD";
                    else if (h == "1080") opt.Label = "1080p HD";
                    else if (h == "720") opt.Label = "720p";
                    else if (h == "480") opt.Label = "480p";
                    else if (h == "360") opt.Label = "360p";
                    else if (h == "240") opt.Label = "240p";
                    else if (h == "144") opt.Label = "144p";
                }
                metadata.SelectedQuality = metadata.AvailableOptions.First().Label;
            }
        }

        if (platform == PlatformType.TikTok && (url.Contains("/photo/") || metadata.ThumbnailUrl.Contains("photomode")))
        {
            metadata.SelectedFormat = "Foto";
            metadata.SelectedQuality = "Terbaik (Resolusi Asli)";

            if (metadata.CarouselItems.Count == 0 && root.TryGetProperty("thumbnails", out var tProp) && tProp.ValueKind == JsonValueKind.Array)
            {
                int idx = 1;
                var added = new HashSet<string>();
                foreach (var t in tProp.EnumerateArray())
                {
                    var u = t.TryGetProperty("url", out var up) ? up.GetString() : null;
                    if (!string.IsNullOrEmpty(u) && u.Contains("photomode") && added.Add(u))
                    {
                        metadata.CarouselItems.Add(new CarouselMediaItem
                        {
                            Index = idx++,
                            ThumbnailUrl = u,
                            MediaUrl = u,
                            IsVideo = false,
                            IsSelected = true
                        });
                        metadata.DirectDownloadUrls.Add(u);
                    }
                }
            }

            metadata.IsCarousel = metadata.CarouselItems.Count > 1;
            metadata.ContentType = metadata.IsCarousel ? "Carousel" : "Foto";

            metadata.AvailableOptions.Clear();
            metadata.AvailableOptions.Add(new MediaOption { Id = "best", Label = "Terbaik (Resolusi Asli)", Resolution = "Original" });
            metadata.AvailableOptions.Add(new MediaOption { Id = "medium", Label = "Sedang", Resolution = "Medium" });
            metadata.AvailableOptions.Add(new MediaOption { Id = "low", Label = "Hemat data", Resolution = "Low" });
        }

        return metadata;
    }

    public async Task<YouTubePlaylistMetadata> GetPlaylistMetadataAsync(string url, PlatformType platform, CancellationToken ct = default)
    {
        var outputBuilder = new System.Text.StringBuilder();
        var ytdlpArgs = new List<string>
        {
            "--flat-playlist",
            "--dump-single-json",
            "--no-warnings",
            "--skip-download",
            "--force-ipv4",
            "--extractor-args", "youtube:player_client=android"
        };

        var ytCookies = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NesiaDownloader",
            "cookies_youtube.txt"
        );
        if (File.Exists(ytCookies))
        {
            ytdlpArgs.Add("--cookies");
            ytdlpArgs.Add(ytCookies);
        }

        ytdlpArgs.Add(url);

        var cmd = Cli.Wrap("yt-dlp")
            .WithArguments(ytdlpArgs)
            .WithStandardOutputPipe(PipeTarget.ToStringBuilder(outputBuilder))
            .WithValidation(CommandResultValidation.None);

        var result = await cmd.ExecuteAsync(ct);
        if (result.ExitCode != 0 || outputBuilder.Length == 0)
        {
            throw new InvalidOperationException("Gagal mengambil informasi playlist/album. Pastikan tautan bersifat publik lalu coba lagi.");
        }

        using var doc = JsonDocument.Parse(outputBuilder.ToString());
        var root = doc.RootElement;

        var playlist = new YouTubePlaylistMetadata
        {
            Url = url,
            Platform = platform,
            Title = root.TryGetProperty("title", out var tp) ? tp.GetString() ?? "Playlist" : "Playlist",
            Author = root.TryGetProperty("uploader", out var up) ? up.GetString() ?? "" :
                     (root.TryGetProperty("channel", out var cp) ? cp.GetString() ?? "" : "")
        };

        if (root.TryGetProperty("id", out var idP))
            playlist.Id = idP.GetString() ?? "";

        // Pick best thumbnail
        if (root.TryGetProperty("thumbnails", out var tProp) && tProp.ValueKind == JsonValueKind.Array)
        {
            string? bestThumb = null;
            int maxArea = 0;
            foreach (var t in tProp.EnumerateArray())
            {
                var u = t.TryGetProperty("url", out var upProp) ? upProp.GetString() : null;
                if (string.IsNullOrEmpty(u)) continue;
                int w = t.TryGetProperty("width", out var wp) && wp.TryGetInt32(out var wv) ? wv : 0;
                int h = t.TryGetProperty("height", out var hp) && hp.TryGetInt32(out var hv) ? hv : 0;
                if (w * h > maxArea || bestThumb == null)
                {
                    maxArea = w * h;
                    bestThumb = u;
                }
            }
            playlist.ThumbnailUrl = bestThumb ?? "";
        }

        if (root.TryGetProperty("entries", out var entriesProp) && entriesProp.ValueKind == JsonValueKind.Array)
        {
            int idx = 1;
            foreach (var entry in entriesProp.EnumerateArray())
            {
                var id = entry.TryGetProperty("id", out var eid) ? eid.GetString() ?? "" : "";
                var title = entry.TryGetProperty("title", out var et) ? et.GetString() ?? $"Item #{idx}" : $"Item #{idx}";
                var author = entry.TryGetProperty("uploader", out var ea) ? ea.GetString() ?? "" :
                             (entry.TryGetProperty("channel", out var ec) ? ec.GetString() ?? playlist.Author : playlist.Author);

                string durationStr = "--:--";
                if (entry.TryGetProperty("duration", out var ed) && ed.TryGetDouble(out var durSec) && durSec > 0)
                {
                    var ts = TimeSpan.FromSeconds(durSec);
                    durationStr = ts.TotalHours >= 1 
                        ? ts.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) 
                        : ts.ToString(@"m\:ss", CultureInfo.InvariantCulture);
                }

                string itemThumb = "";
                if (entry.TryGetProperty("thumbnails", out var entryThumbs) && entryThumbs.ValueKind == JsonValueKind.Array)
                {
                    foreach (var th in entryThumbs.EnumerateArray())
                    {
                        var tu = th.TryGetProperty("url", out var tup) ? tup.GetString() : null;
                        if (!string.IsNullOrEmpty(tu)) itemThumb = tu;
                    }
                }
                if (string.IsNullOrEmpty(itemThumb) && !string.IsNullOrEmpty(id))
                {
                    itemThumb = $"https://i.ytimg.com/vi/{id}/hqdefault.jpg";
                }

                var itemUrl = platform == PlatformType.YouTubeMusic
                    ? $"https://music.youtube.com/watch?v={id}"
                    : $"https://www.youtube.com/watch?v={id}";

                playlist.Items.Add(new YouTubePlaylistItem
                {
                    Index = idx++,
                    Id = id,
                    Title = title,
                    Author = author,
                    Duration = durationStr,
                    ThumbnailUrl = itemThumb,
                    Url = itemUrl,
                    IsSelected = true
                });
            }
        }

        if (string.IsNullOrEmpty(playlist.ThumbnailUrl) && playlist.Items.Count > 0)
        {
            playlist.ThumbnailUrl = playlist.Items[0].ThumbnailUrl;
        }

        return playlist;
    }

    private string GetDestinationDirectory(DownloadItem item)
    {
        var settings = storageService.GetSettings();
        var baseDir = settings.DownloadFolderPath;

        if (item.Platform == PlatformType.Instagram)
        {
            var invalidChars = Path.GetInvalidFileNameChars();
            var author = !string.IsNullOrWhiteSpace(item.Author) ? item.Author.Trim() : "Instagram";
            var cleanAuthor = new string(author.Where(c => !invalidChars.Contains(c) && c != '/' && c != '\\').ToArray()).Trim();
            if (!string.IsNullOrWhiteSpace(cleanAuthor) && cleanAuthor != "Instagram" && !cleanAuthor.StartsWith('@'))
            {
                cleanAuthor = "@" + cleanAuthor;
            }
            if (!string.IsNullOrWhiteSpace(item.SubCategory))
            {
                var segments = item.SubCategory.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => new string(s.Where(c => !invalidChars.Contains(c)).ToArray()).Trim())
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .ToArray();

                if (segments.Length > 0)
                {
                    var parts = new List<string> { baseDir, "Instagram", cleanAuthor };
                    parts.AddRange(segments);
                    return Path.Combine(parts.ToArray());
                }
            }

            return Path.Combine(baseDir, "Instagram", cleanAuthor);
        }
        else if (item.Platform == PlatformType.TikTok)
        {
            var invalidChars = Path.GetInvalidFileNameChars();
            var author = !string.IsNullOrWhiteSpace(item.Author) ? item.Author.Trim() : "TikTok";
            var cleanAuthor = new string(author.Where(c => !invalidChars.Contains(c) && c != '/' && c != '\\').ToArray()).Trim();
            if (!string.IsNullOrWhiteSpace(cleanAuthor) && cleanAuthor != "TikTok" && !cleanAuthor.StartsWith('@'))
            {
                cleanAuthor = "@" + cleanAuthor;
            }
            if (!string.IsNullOrWhiteSpace(item.SubCategory))
            {
                var cleanSub = new string(item.SubCategory.Where(c => !invalidChars.Contains(c) && c != '/' && c != '\\').ToArray()).Trim();
                if (!string.IsNullOrWhiteSpace(cleanSub))
                {
                    return Path.Combine(baseDir, "TikTok", cleanAuthor, cleanSub);
                }
            }

            return Path.Combine(baseDir, "TikTok", cleanAuthor);
        }
        else if (item.Platform == PlatformType.X)
        {
            var invalidChars = Path.GetInvalidFileNameChars();
            var author = !string.IsNullOrWhiteSpace(item.Author) ? item.Author.Trim() : "X";
            var cleanAuthor = new string(author.Where(c => !invalidChars.Contains(c) && c != '/' && c != '\\').ToArray()).Trim();
            if (!string.IsNullOrWhiteSpace(cleanAuthor) && cleanAuthor != "X" && !cleanAuthor.StartsWith('@'))
            {
                cleanAuthor = "@" + cleanAuthor;
            }
            return Path.Combine(baseDir, "X", cleanAuthor);
        }
        else if (item.Platform == PlatformType.YouTube)
        {
            var invalidChars = Path.GetInvalidFileNameChars();
            var author = !string.IsNullOrWhiteSpace(item.Author) ? item.Author.Trim() : "YouTube";
            var cleanAuthor = new string(author.Where(c => !invalidChars.Contains(c) && c != '/' && c != '\\').ToArray()).Trim();
            if (string.IsNullOrWhiteSpace(cleanAuthor)) cleanAuthor = "YouTube";

            if (!string.IsNullOrWhiteSpace(item.SubCategory))
            {
                var cleanSub = new string(item.SubCategory.Where(c => !invalidChars.Contains(c) && c != '/' && c != '\\').ToArray()).Trim();
                if (!string.IsNullOrWhiteSpace(cleanSub))
                {
                    return Path.Combine(baseDir, "YouTube", cleanAuthor, cleanSub);
                }
            }

            return Path.Combine(baseDir, "YouTube", cleanAuthor);
        }
        else if (item.Platform == PlatformType.YouTubeMusic)
        {
            var invalidChars = Path.GetInvalidFileNameChars();
            var author = !string.IsNullOrWhiteSpace(item.Author) ? item.Author.Trim() : "YouTube Music";
            var cleanAuthor = new string(author.Where(c => !invalidChars.Contains(c) && c != '/' && c != '\\').ToArray()).Trim();
            if (string.IsNullOrWhiteSpace(cleanAuthor)) cleanAuthor = "YouTube Music";

            if (!string.IsNullOrWhiteSpace(item.Album))
            {
                var cleanAlbum = new string(item.Album.Where(c => !invalidChars.Contains(c) && c != '/' && c != '\\').ToArray()).Trim();
                if (!string.IsNullOrWhiteSpace(cleanAlbum))
                {
                    return Path.Combine(baseDir, "YouTube Music", cleanAuthor, cleanAlbum);
                }
            }

            return Path.Combine(baseDir, "YouTube Music", cleanAuthor);
        }

        return baseDir;
    }

    public async Task<string?> DownloadAsync(
        DownloadItem item, 
        Action<double, string, string, string> onProgress, 
        CancellationToken ct = default)
    {
        // Resolusi dinamis seluruh slide gambar jika ini adalah TikTok Carousel/Foto 
        // dan belum diekstrak lengkap (KHUSUS postingan foto / carousel, BUKAN video)
        bool isTikTokPhotoOrCarousel = item.Platform == PlatformType.TikTok && 
            (item.IsCarousel || 
             item.Url.Contains("/photo/") || 
             item.FormatDescription.Contains("Foto", StringComparison.OrdinalIgnoreCase) || 
             item.FormatDescription.Contains("Photo", StringComparison.OrdinalIgnoreCase) || 
             item.FormatDescription.Contains("Carousel", StringComparison.OrdinalIgnoreCase) ||
             item.Extension.Equals("jpg", StringComparison.OrdinalIgnoreCase) ||
             item.Extension.Equals("jpeg", StringComparison.OrdinalIgnoreCase));

        if (isTikTokPhotoOrCarousel)
        {
            if (item.DirectDownloadUrls.Count == 0 || (item.IsCarousel && item.DirectDownloadUrls.Count <= 1))
            {
                MediaMetadata? meta = null;
                string? lastError = null;

                for (int attempt = 1; attempt <= 3; attempt++)
                {
                    try
                    {
                        onProgress(5.0 * attempt, "0 KB/dtk", "--", "--");
                        meta = await ExtractTikTokMetadataAsync(item.Url, ct);
                        if (meta is not null && meta.DirectDownloadUrls.Count > 0)
                        {
                            break;
                        }
                    }
                    catch (Exception ex)
                    {
                        lastError = ex.Message;
                    }

                    if (attempt < 3 && !ct.IsCancellationRequested)
                    {
                        await Task.Delay(1500 * attempt, ct);
                    }
                }

                if (meta is not null && meta.DirectDownloadUrls.Count > 0 && (meta.IsCarousel || meta.SelectedFormat == "Foto" || item.Url.Contains("/photo/")))
                {
                    item.DirectDownloadUrls = meta.DirectDownloadUrls;
                    item.IsCarousel = meta.IsCarousel;
                    if (string.IsNullOrEmpty(item.ThumbnailUrl) && !string.IsNullOrEmpty(meta.ThumbnailUrl))
                    {
                        item.ThumbnailUrl = meta.ThumbnailUrl;
                    }
                    item.FormatDescription = meta.IsCarousel 
                        ? $"TikTok · Carousel ({meta.DirectDownloadUrls.Count} Berkas) · 1080p"
                        : "TikTok · Foto HD · 1080p";
                    return await DownloadDirectAsync(item, onProgress, ct);
                }
                else
                {
                    // JANGAN PERNAH panggil yt-dlp untuk postingan foto/carousel TikTok!
                    throw new InvalidOperationException(!string.IsNullOrWhiteSpace(lastError)
                        ? lastError
                        : "Gagal mengambil slide foto TikTok dari server setelah beberapa percobaan. Silakan coba klik unduh ulang.");
                }
            }
            else
            {
                return await DownloadDirectAsync(item, onProgress, ct);
            }
        }

        // Direct download HANYA untuk berkas yang aman diunduh langsung (Instagram semua, atau TikTok foto/carousel)
        // TikTok Video TIDAK boleh diunduh via DownloadDirectAsync karena stream URL TikTok butuh yt-dlp
        if (item.DirectDownloadUrls.Count > 0 && !(item.Platform == PlatformType.TikTok && item.Extension.Equals("mp4", StringComparison.OrdinalIgnoreCase)))
        {
            return await DownloadDirectAsync(item, onProgress, ct);
        }

        // Failsafe: Jika URL masih berupa /photo/, cek apakah format Audio atau Foto
        if (item.Url.Contains("/photo/"))
        {
            if (item.Extension.Equals("mp3", StringComparison.OrdinalIgnoreCase) || item.FormatDescription.Contains("Audio", StringComparison.OrdinalIgnoreCase))
            {
                var meta = await ExtractTikTokMetadataAsync(item.Url, ct);
                if (meta != null)
                {
                    if (string.IsNullOrEmpty(item.ThumbnailUrl) && !string.IsNullOrEmpty(meta.ThumbnailUrl))
                    {
                        item.ThumbnailUrl = meta.ThumbnailUrl;
                    }
                    if (!string.IsNullOrWhiteSpace(meta.AudioUrl))
                    {
                        item.DirectDownloadUrls = [ meta.AudioUrl ];
                        return await DownloadDirectAsync(item, onProgress, ct);
                    }
                }
                throw new InvalidOperationException("Postingan foto TikTok ini tidak memiliki trek audio/musik terpisah untuk diunduh.");
            }

            throw new InvalidOperationException("Tautan foto TikTok (/photo/) tidak didukung oleh mesin yt-dlp.");
        }

        var downloadDir = GetDestinationDirectory(item);
        Directory.CreateDirectory(downloadDir);

        var args = new List<string>
        {
            "--no-warnings",
            "--newline",
            "--retries", "10",
            "--extractor-retries", "10",
            "--fragment-retries", "10",
            "--retry-sleep", "2",
            "--retry-sleep", "extractor:2",
            "--socket-timeout", "30",
            "--force-ipv4",
            "-N", "8",
            "--http-chunk-size", "10M",
            "--buffer-size", "64K",
            "-P", downloadDir
        };

        if (item.Platform == PlatformType.YouTubeMusic)
        {
            args.Add("-o");
            args.Add("%(artist,uploader)s - %(title)s.%(ext)s");
        }
        else
        {
            args.Add("-o");
            args.Add("%(title).120B [%(id)s].%(ext)s");
        }

        if (item.Platform == PlatformType.YouTube || item.Platform == PlatformType.YouTubeMusic)
        {
            args.Add("--remote-components");
            args.Add("ejs:github");
            args.Add("--extractor-args");
            args.Add("youtube:player_client=tv,web_embedded,android");

            var ytCookies = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NesiaDownloader",
                "cookies_youtube.txt"
            );
            if (File.Exists(ytCookies))
            {
                args.Add("--cookies");
                args.Add(ytCookies);
            }
        }

        bool isAudioOnly = item.Platform == PlatformType.YouTubeMusic ||
                           item.FormatDescription.Contains("Audio", StringComparison.OrdinalIgnoreCase) ||
                           item.Extension.Equals("mp3", StringComparison.OrdinalIgnoreCase) ||
                           item.Extension.Equals("m4a", StringComparison.OrdinalIgnoreCase) ||
                           item.Extension.Equals("opus", StringComparison.OrdinalIgnoreCase);

        if (isAudioOnly)
        {
            if (item.Extension.Equals("mp3", StringComparison.OrdinalIgnoreCase) ||
                item.FormatDescription.Contains("MP3", StringComparison.OrdinalIgnoreCase))
            {
                args.Add("-f");
                args.Add("bestaudio/best");
                args.Add("-x");
                args.Add("--audio-format");
                args.Add("mp3");
                args.Add("--audio-quality");
                if (item.FormatDescription.Contains("128", StringComparison.OrdinalIgnoreCase))
                    args.Add("5");
                else if (item.FormatDescription.Contains("192", StringComparison.OrdinalIgnoreCase))
                    args.Add("2");
                else if (item.FormatDescription.Contains("256", StringComparison.OrdinalIgnoreCase))
                    args.Add("1");
                else
                    args.Add("0"); // 320 kbps / LAME best
            }
            else if (item.Extension.Equals("m4a", StringComparison.OrdinalIgnoreCase) ||
                     item.FormatDescription.Contains("M4A", StringComparison.OrdinalIgnoreCase))
            {
                args.Add("-f");
                args.Add("bestaudio[ext=m4a]/bestaudio/best");
                args.Add("-x");
                args.Add("--audio-format");
                args.Add("m4a");
            }
            else if (item.Extension.Equals("opus", StringComparison.OrdinalIgnoreCase) ||
                     item.FormatDescription.Contains("OPUS", StringComparison.OrdinalIgnoreCase))
            {
                args.Add("-f");
                args.Add("bestaudio[ext=webm]/bestaudio/best");
                args.Add("-x");
                args.Add("--audio-format");
                args.Add("opus");
            }
            else
            {
                // Fallback: untouched bit-for-bit stream
                args.Add("-f");
                args.Add("bestaudio/best");
                args.Add("-x");
                args.Add("--audio-format");
                args.Add("best");
            }

            args.Add("--embed-metadata");
            if (item.IncludeAlbumArt)
            {
                args.Add("--embed-thumbnail");
            }
        }
        else
        {
            // Video format (YouTube and others)
            int heightLimit = 0;
            if (item.FormatDescription.Contains("4K", StringComparison.OrdinalIgnoreCase) || item.FormatDescription.Contains("2160p", StringComparison.OrdinalIgnoreCase))
                heightLimit = 2160;
            else if (item.FormatDescription.Contains("1440p", StringComparison.OrdinalIgnoreCase) || item.FormatDescription.Contains("2K", StringComparison.OrdinalIgnoreCase))
                heightLimit = 1440;
            else if (item.FormatDescription.Contains("1080p", StringComparison.OrdinalIgnoreCase))
                heightLimit = 1080;
            else if (item.FormatDescription.Contains("720p", StringComparison.OrdinalIgnoreCase))
                heightLimit = 720;
            else if (item.FormatDescription.Contains("480p", StringComparison.OrdinalIgnoreCase))
                heightLimit = 480;
            else if (item.FormatDescription.Contains("360p", StringComparison.OrdinalIgnoreCase))
                heightLimit = 360;
            else if (item.FormatDescription.Contains("240p", StringComparison.OrdinalIgnoreCase))
                heightLimit = 240;
            else if (item.FormatDescription.Contains("144p", StringComparison.OrdinalIgnoreCase))
                heightLimit = 144;

            if (heightLimit == 0)
            {
                var hMatch = Regex.Match(item.FormatDescription, @"(\d{3,4})p?");
                if (hMatch.Success && int.TryParse(hMatch.Groups[1].Value, out var parsedH))
                {
                    heightLimit = parsedH;
                }
            }

            if (heightLimit > 0)
            {
                args.Add("-f");
                args.Add($"bestvideo[height<={heightLimit}]+bestaudio/best[height<={heightLimit}]/best");
            }
            else
            {
                args.Add("-f");
                args.Add("bestvideo+bestaudio/best");
            }

            var mergeFmt = item.Extension.Equals("webm", StringComparison.OrdinalIgnoreCase) ? "webm" : "mp4";
            args.Add("--merge-output-format");
            args.Add(mergeFmt);

            args.Add("--embed-metadata");
            args.Add("--embed-thumbnail");

            if (item.IncludeSubtitles)
            {
                args.Add("--write-subs");
                args.Add("--sub-langs");
                args.Add("id.*,en.*");
                args.Add("--embed-subs");
            }
        }

        if (item.Platform == PlatformType.X)
        {
            var cookieFile = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NesiaDownloader",
                "cookies_x.txt"
            );
            if (File.Exists(cookieFile))
            {
                args.Add("--cookies");
                args.Add(cookieFile);
            }
        }
        else if (item.Platform == PlatformType.TikTok)
        {
            var cookieFile = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NesiaDownloader",
                "cookies_tiktok.txt"
            );
            if (File.Exists(cookieFile))
            {
                args.Add("--cookies");
                args.Add(cookieFile);
            }
        }

        args.Add(item.Url);

        string? destinationFile = null;
        string? lastErrorLine = null;
        CommandResult? result = null;

        int maxAttempts = 3;
        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            destinationFile = null;
            lastErrorLine = null;

            var cmd = Cli.Wrap("yt-dlp")
                .WithArguments(args)
                .WithStandardOutputPipe(PipeTarget.ToDelegate(line =>
                {
                    ParseStdOutput(line, onProgress, ref destinationFile, downloadDir);
                }))
                .WithStandardErrorPipe(PipeTarget.ToDelegate(errLine =>
                {
                    if (!string.IsNullOrWhiteSpace(errLine) && !errLine.StartsWith("WARNING:"))
                    {
                        lastErrorLine = errLine.Trim();
                    }
                    ParseStdOutput(errLine, onProgress, ref destinationFile, downloadDir);
                }))
                .WithValidation(CommandResultValidation.None);

            result = await cmd.ExecuteAsync(ct);
            if (result.ExitCode == 0)
            {
                break;
            }

            bool isTransientNetwork = !string.IsNullOrWhiteSpace(lastErrorLine) &&
                (lastErrorLine.Contains("Could not resolve host", StringComparison.OrdinalIgnoreCase) ||
                 lastErrorLine.Contains("curl: (6)", StringComparison.OrdinalIgnoreCase) ||
                 lastErrorLine.Contains("TransportError", StringComparison.OrdinalIgnoreCase) ||
                 lastErrorLine.Contains("Connection reset", StringComparison.OrdinalIgnoreCase) ||
                 lastErrorLine.Contains("Remote disconnected", StringComparison.OrdinalIgnoreCase) ||
                 lastErrorLine.Contains("timed out", StringComparison.OrdinalIgnoreCase) ||
                 lastErrorLine.Contains("Temporary failure in name resolution", StringComparison.OrdinalIgnoreCase));

            if (isTransientNetwork && attempt < maxAttempts && !ct.IsCancellationRequested)
            {
                onProgress(2.0, "Koneksi terganggu, mencoba ulang...", "--", "--");
                await Task.Delay(1500 * attempt, ct);
                continue;
            }

            break;
        }

        if (result == null || result.ExitCode != 0)
        {
            // If download failed due to subtitles (e.g. YouTube HTTP 429 Too Many Requests on subtitle timedtext),
            // automatically retry downloading the media without subtitles so the video is saved successfully!
            if (item.IncludeSubtitles && !string.IsNullOrWhiteSpace(lastErrorLine) &&
                (lastErrorLine.Contains("subtitles", StringComparison.OrdinalIgnoreCase) || 
                 lastErrorLine.Contains("subtitle", StringComparison.OrdinalIgnoreCase)))
            {
                onProgress(5.0, "0 KB/dtk", "--", "--");
                var retryItem = new DownloadItem
                {
                    Id = item.Id,
                    Url = item.Url,
                    Platform = item.Platform,
                    Title = item.Title,
                    Author = item.Author,
                    Album = item.Album,
                    ThumbnailUrl = item.ThumbnailUrl,
                    FormatDescription = item.FormatDescription,
                    Extension = item.Extension,
                    Status = item.Status,
                    DirectDownloadUrls = item.DirectDownloadUrls,
                    IsCarousel = item.IsCarousel,
                    IncludeAlbumArt = item.IncludeAlbumArt,
                    IncludeSubtitles = false,
                    SubCategory = item.SubCategory
                };
                return await DownloadAsync(retryItem, onProgress, ct);
            }

            // If download failed due to missing mutagen during postprocessing (e.g. embedding album art into Opus/Ogg)
            if (item.IncludeAlbumArt && !string.IsNullOrWhiteSpace(lastErrorLine) &&
                lastErrorLine.Contains("mutagen", StringComparison.OrdinalIgnoreCase))
            {
                onProgress(5.0, "0 KB/dtk", "--", "--");
                var retryItem = new DownloadItem
                {
                    Id = item.Id,
                    Url = item.Url,
                    Platform = item.Platform,
                    Title = item.Title,
                    Author = item.Author,
                    Album = item.Album,
                    ThumbnailUrl = item.ThumbnailUrl,
                    FormatDescription = item.FormatDescription,
                    Extension = item.Extension,
                    Status = item.Status,
                    DirectDownloadUrls = item.DirectDownloadUrls,
                    IsCarousel = item.IsCarousel,
                    IncludeAlbumArt = false,
                    IncludeSubtitles = item.IncludeSubtitles,
                    SubCategory = item.SubCategory
                };
                return await DownloadAsync(retryItem, onProgress, ct);
            }

            // If download failed for TikTok, attempt direct download if direct URLs exist, or extract direct video stream URL
            if (item.Platform == PlatformType.TikTok)
            {
                if (item.DirectDownloadUrls.Count == 0)
                {
                    try
                    {
                        onProgress(5.0, "Mencoba jalur alternatif...", "--", "--");
                        var meta = await ExtractTikTokMetadataAsync(item.Url, ct);
                        if (meta != null && meta.DirectDownloadUrls.Count > 0)
                        {
                            item.DirectDownloadUrls = meta.DirectDownloadUrls;
                            if (string.IsNullOrEmpty(item.ThumbnailUrl) && !string.IsNullOrEmpty(meta.ThumbnailUrl))
                            {
                                item.ThumbnailUrl = meta.ThumbnailUrl;
                            }
                        }
                    }
                    catch (Exception exExtract)
                    {
                        Console.WriteLine($"[YtDlpEngine] TikTok in-process fallback extraction notice: {exExtract.Message}");
                    }
                }

                if (item.DirectDownloadUrls.Count > 0)
                {
                    try
                    {
                        onProgress(5.0, "0 KB/dtk", "--", "--");
                        return await DownloadDirectAsync(item, onProgress, ct);
                    }
                    catch (Exception exDirect)
                    {
                        Console.WriteLine($"[YtDlpEngine] TikTok direct fallback notice: {exDirect.Message}");
                    }
                }

                if (!string.IsNullOrWhiteSpace(lastErrorLine) &&
                    (lastErrorLine.Contains("permission to view this post", StringComparison.OrdinalIgnoreCase) ||
                     lastErrorLine.Contains("Log into an account that has access", StringComparison.OrdinalIgnoreCase) ||
                     lastErrorLine.Contains("--cookies", StringComparison.OrdinalIgnoreCase)))
                {
                    var cookieFile = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "NesiaDownloader",
                        "cookies_tiktok.txt"
                    );
                    if (File.Exists(cookieFile))
                    {
                        throw new InvalidOperationException("Gagal mengunduh: Sesi login TikTok telah kedaluwarsa atau akun Anda tidak memiliki izin untuk melihat video ini. Silakan buka Pengaturan dan masuk ulang ke akun TikTok Anda.");
                    }
                    else
                    {
                        throw new InvalidOperationException("Gagal mengunduh: Video TikTok ini memerlukan izin akses/login. Silakan buka Pengaturan dan masuk ke akun TikTok Anda terlebih dahulu.");
                    }
                }
            }

            throw new InvalidOperationException(!string.IsNullOrWhiteSpace(lastErrorLine)
                ? $"Gagal mengunduh media: {lastErrorLine}"
                : $"Gagal mengunduh media. Kode keluar: {result?.ExitCode ?? -1}");
        }

        if (destinationFile != null && !File.Exists(destinationFile))
        {
            // If intermediate stream file was deleted post audio extraction, check final extension file
            var altExt = Path.ChangeExtension(destinationFile, item.Extension);
            if (File.Exists(altExt))
            {
                destinationFile = altExt;
            }
            else
            {
                // Try searching for file with matching base name in download directory
                var baseName = Path.GetFileNameWithoutExtension(destinationFile);
                if (Directory.Exists(downloadDir))
                {
                    var dirInfo = new DirectoryInfo(downloadDir);
                    var matchFile = dirInfo.GetFiles(baseName + ".*")
                        .Where(f => !f.Name.EndsWith(".part", StringComparison.OrdinalIgnoreCase) && 
                                    !f.Name.EndsWith(".ytdl", StringComparison.OrdinalIgnoreCase) &&
                                    !f.Name.EndsWith(".temp", StringComparison.OrdinalIgnoreCase))
                        .OrderByDescending(f => f.LastWriteTimeUtc)
                        .FirstOrDefault();
                    if (matchFile != null)
                    {
                        destinationFile = matchFile.FullName;
                    }
                }
            }
        }

        var finalResult = (destinationFile != null && File.Exists(destinationFile)) 
            ? destinationFile 
            : FindLatestFileInDirectory(downloadDir);
        if (!string.IsNullOrEmpty(finalResult))
        {
            item.OutputFilePaths = [ finalResult ];
        }
        return finalResult;
    }

    private static void ParseStdOutput(
        string line, 
        Action<double, string, string, string> onProgress, 
        ref string? destinationFile,
        string downloadDir)
    {
        if (string.IsNullOrWhiteSpace(line)) return;

        string? candidate = null;

        if (line.Contains("Destination:", StringComparison.OrdinalIgnoreCase))
        {
            var idx = line.IndexOf("Destination:", StringComparison.OrdinalIgnoreCase);
            candidate = line.Substring(idx + "Destination:".Length).Trim().Trim('"');
        }
        else if (line.Contains("Merging formats into", StringComparison.OrdinalIgnoreCase))
        {
            var idx = line.IndexOf("Merging formats into", StringComparison.OrdinalIgnoreCase);
            candidate = line.Substring(idx + "Merging formats into".Length).Trim().Trim('"');
        }
        else if (line.Contains("Moving to", StringComparison.OrdinalIgnoreCase))
        {
            var idx = line.IndexOf("Moving to", StringComparison.OrdinalIgnoreCase);
            candidate = line.Substring(idx + "Moving to".Length).Trim().Trim('"');
        }
        else if (line.Contains("[download]") && line.Contains("has already been downloaded", StringComparison.OrdinalIgnoreCase))
        {
            var matchDownloaded = Regex.Match(line, @"\[download\]\s+(.+?)\s+has already been downloaded", RegexOptions.IgnoreCase);
            if (matchDownloaded.Success)
            {
                candidate = matchDownloaded.Groups[1].Value.Trim().Trim('"');
            }
        }

        if (!string.IsNullOrWhiteSpace(candidate))
        {
            if (!Path.IsPathRooted(candidate))
                candidate = Path.Combine(downloadDir, candidate);
            destinationFile = candidate;
        }

        // Progress match: [download]  42.5% of ~  20.50MiB at    4.20MiB/s ETA 00:03
        var match = ProgressRegex.Match(line);
        if (match.Success)
        {
            if (double.TryParse(match.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out var pct))
            {
                var total = match.Groups[2].Value.Trim();
                var speed = match.Groups[3].Value.Trim().Replace("iB/s", "B/dtk").Replace("B/s", "B/dtk");
                var eta = match.Groups[4].Value.Trim() + " lagi";

                onProgress(pct, speed, eta, total);
            }
        }
    }

    private static readonly HttpClient DirectHttpClient;

    static YtDlpEngine()
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(15),
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
            MaxConnectionsPerServer = 100,
            AutomaticDecompression = System.Net.DecompressionMethods.All,
            AllowAutoRedirect = true,
            EnableMultipleHttp2Connections = true,
            ConnectTimeout = TimeSpan.FromSeconds(15)
        };

        DirectHttpClient = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromMinutes(10),
            DefaultRequestVersion = System.Net.HttpVersion.Version20,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower
        };
        DirectHttpClient.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36");
    }



    private async Task<MediaMetadata?> ExtractXMetadataAsync(string url, CancellationToken ct)
    {
        // Ekstraksi X in-process via IXScraperEngine (FxTwitter / VxTwitter REST API - ~150ms 10x lebih cepat)
        try
        {
            var inProcessMeta = await _xScraperEngine.ExtractMetadataAsync(url, ct);
            if (inProcessMeta != null && (inProcessMeta.DirectDownloadUrls.Count > 0 || inProcessMeta.CarouselItems.Count > 0))
            {
                Console.WriteLine($"[YtDlpEngine] Successfully extracted X post via XScraperEngine: {inProcessMeta.Title}");
                return inProcessMeta;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[YtDlpEngine] XScraperEngine in-process attempt notice: {ex.Message}");
        }

        return null;
    }

    private async Task<MediaMetadata?> ExtractInstagramMetadataAsync(string url, CancellationToken ct)
    {
        var settings = storageService.GetSettings();
        var sessionId = settings.InstagramSessionId;
        string? lastError = null;

        // 1. Ekstraksi Postingan Instagram via JavaScript Engine (Jint) sebagai ENGINE UTAMA
        try
        {
            var jsMeta = await jsEngineService.ExtractInstagramPostAsync(url, sessionId, ct);
            if (jsMeta != null && (!string.IsNullOrEmpty(jsMeta.ThumbnailUrl) || jsMeta.DirectDownloadUrls.Count > 0))
            {
                Console.WriteLine($"[YtDlpEngine] Successfully extracted Instagram post via JavaScript Engine: {jsMeta.Title}");
                return jsMeta;
            }
        }
        catch (Exception jsEx)
        {
            lastError = jsEx.Message;
            Console.WriteLine($"[YtDlpEngine] JavaScript Engine notice for post: {jsEx.Message}");
            if (jsEx.Message.Contains("Privat", StringComparison.OrdinalIgnoreCase) || 
                jsEx.Message.Contains("login", StringComparison.OrdinalIgnoreCase) ||
                jsEx.Message.Contains("Story", StringComparison.OrdinalIgnoreCase))
            {
                throw;
            }
        }

        return null;
    }

    private async Task<MediaMetadata?> ExtractTikTokMetadataAsync(string url, CancellationToken ct)
    {
        // Ekstraksi TikTok via C# In-Process Scraper Engine sebagai ENGINE UTAMA (10x Lebih Cepat: ~200-400ms)
        try
        {
            var inProcessMeta = await _tikTokScraperEngine.ExtractMetadataAsync(url, ct);
            if (inProcessMeta != null && (!string.IsNullOrEmpty(inProcessMeta.ThumbnailUrl) || inProcessMeta.DirectDownloadUrls.Count > 0))
            {
                Console.WriteLine($"[YtDlpEngine] Successfully extracted TikTok media via In-Process C# Engine: {inProcessMeta.Title}");
                return inProcessMeta;
            }
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (Exception scEx)
        {
            Console.WriteLine($"[YtDlpEngine] In-Process TikTok engine note: {scEx.Message}");
        }

        return null;
    }

    private async Task<string?> DownloadDirectAsync(
        DownloadItem item, 
        Action<double, string, string, string> onProgress, 
        CancellationToken ct)
    {
        var downloadDir = GetDestinationDirectory(item);
        Directory.CreateDirectory(downloadDir);

        var totalFiles = item.DirectDownloadUrls.Count;
        if (totalFiles == 0) return null;

        var invalidChars = Path.GetInvalidFileNameChars();
        var cleanTitle = new string(item.Title.Where(c => !invalidChars.Contains(c)).ToArray()).Trim();
        if (string.IsNullOrWhiteSpace(cleanTitle))
            cleanTitle = $"{item.Platform}_{DateTime.Now:yyyyMMdd_HHmmss}";
        if (cleanTitle.Length > 80)
            cleanTitle = cleanTitle[..80].Trim();

        if (totalFiles > 1)
        {
            return await DownloadDirectParallelBatchAsync(item, downloadDir, cleanTitle, onProgress, ct);
        }
        else
        {
            return await DownloadDirectSingleItemAsync(item, downloadDir, cleanTitle, onProgress, ct);
        }
    }

    private async Task<string?> DownloadDirectParallelBatchAsync(
        DownloadItem item,
        string downloadDir,
        string cleanTitle,
        Action<double, string, string, string> onProgress,
        CancellationToken ct)
    {
        var totalFiles = item.DirectDownloadUrls.Count;
        var targetPaths = new string[totalFiles];
        var partPaths = new string[totalFiles];
        var fileBytesDownloaded = new long[totalFiles];
        var fileTotalBytes = new long[totalFiles];
        Array.Fill(fileTotalBytes, -1L);

        // Alokasikan nama berkas target yang unik terlebih dahulu untuk menghindari konflik
        for (int i = 0; i < totalFiles; i++)
        {
            var fileUrl = item.DirectDownloadUrls[i];
            var ext = ResolveDirectExtension(fileUrl, item.Extension);
            string fileName = $"{cleanTitle} ({i + 1} dari {totalFiles}).{ext}";
            string targetPath = Path.Combine(downloadDir, fileName);
            int collisionIdx = 1;
            while (File.Exists(targetPath) || targetPaths.Take(i).Contains(targetPath))
            {
                fileName = $"{cleanTitle} ({i + 1} dari {totalFiles})_{collisionIdx}.{ext}";
                targetPath = Path.Combine(downloadDir, fileName);
                collisionIdx++;
            }
            targetPaths[i] = targetPath;
            partPaths[i] = targetPath + ".part";
        }

        var overallSw = Stopwatch.StartNew();
        long totalBytesDownloadedAcrossAll = 0;
        int completedCount = 0;
        long lastUiUpdateMs = 0;

        void ReportBatchProgress(bool force = false)
        {
            var nowMs = overallSw.ElapsedMilliseconds;
            if (!force && nowMs - lastUiUpdateMs < 100) return;
            lastUiUpdateMs = nowMs;

            var elapsedSec = overallSw.Elapsed.TotalSeconds + 0.001;
            var totalRead = Interlocked.Read(ref totalBytesDownloadedAcrossAll);
            var speedBytesPerSec = totalRead / elapsedSec;
            var speedText = FormatSpeed(speedBytesPerSec);

            double sumFilePcts = 0;
            for (int idx = 0; idx < totalFiles; idx++)
            {
                var fTotal = fileTotalBytes[idx];
                var fRead = Interlocked.Read(ref fileBytesDownloaded[idx]);
                if (fTotal > 0)
                {
                    sumFilePcts += Math.Min(100.0, (double)fRead / fTotal * 100.0);
                }
                else
                {
                    if (File.Exists(targetPaths[idx]))
                        sumFilePcts += 100.0;
                    else if (fRead > 0)
                        sumFilePcts += 50.0;
                }
            }
            var overallPct = Math.Clamp(sumFilePcts / totalFiles, 0.0, 99.0);

            double etaSec = 0;
            if (overallPct > 0)
            {
                var estTotalSec = elapsedSec / (overallPct / 100.0);
                etaSec = Math.Max(0, estTotalSec - elapsedSec);
            }
            var etaText = etaSec > 0 ? $"{Math.Round(etaSec)} dtk lagi" : "--";
            var sizeText = FormatBytes(totalRead);

            onProgress(overallPct, speedText, etaText, sizeText);
        }

        // Paralel Turbo: Unduh 4 hingga 6 berkas sekaligus secara bersamaan untuk memaksimalkan throughput
        int maxParallelFiles = Math.Clamp(totalFiles, 2, 6);
        using var semaphore = new SemaphoreSlim(maxParallelFiles);

        onProgress(0.0, "0 KB/dtk", "--", "--");

        try
        {
            var downloadTasks = Enumerable.Range(0, totalFiles).Select(async i =>
            {
                await semaphore.WaitAsync(ct);
                try
                {
                    ct.ThrowIfCancellationRequested();
                    var fileUrl = item.DirectDownloadUrls[i];
                    var targetPath = targetPaths[i];
                    var tempPartPath = partPaths[i];

                    HttpResponseMessage? response = null;
                    for (int tryCount = 1; tryCount <= 3; tryCount++)
                    {
                        try
                        {
                            using var req = new HttpRequestMessage(HttpMethod.Get, fileUrl);
                            AddRefererHeader(req, item.Platform);
                            response = await DirectHttpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                            response.EnsureSuccessStatusCode();
                            break;
                        }
                        catch when (tryCount < 3 && !ct.IsCancellationRequested)
                        {
                            response?.Dispose();
                            response = null;
                            await Task.Delay(1000 * tryCount, ct);
                        }
                    }

                    if (response is null)
                    {
                        throw new InvalidOperationException($"Gagal mengunduh berkas ke-{i + 1} dari {totalFiles}. Periksa koneksi internet Anda.");
                    }

                    using (response)
                    {
                        var len = response.Content.Headers.ContentLength ?? -1L;
                        fileTotalBytes[i] = len;

                        var buffer = new byte[262144]; // Buffer 256 KB untuk kecepatan transfer tinggi
                        await using (var contentStream = await response.Content.ReadAsStreamAsync(ct))
                        await using (var fs = new FileStream(tempPartPath, FileMode.Create, FileAccess.Write, FileShare.None, 262144, true))
                        {
                            int read;
                            while ((read = await contentStream.ReadAsync(buffer, 0, buffer.Length, ct)) > 0)
                            {
                                await fs.WriteAsync(buffer.AsMemory(0, read), ct);
                                Interlocked.Add(ref totalBytesDownloadedAcrossAll, read);
                                Interlocked.Add(ref fileBytesDownloaded[i], read);
                                ReportBatchProgress();
                            }
                        }

                        if (File.Exists(tempPartPath))
                        {
                            targetPath = AutoAdjustExtensionFromTempFile(tempPartPath, targetPath);
                            targetPaths[i] = targetPath;
                            File.Move(tempPartPath, targetPath, overwrite: true);
                        }
                        Interlocked.Increment(ref completedCount);
                        ReportBatchProgress(force: true);
                    }
                }
                finally
                {
                    semaphore.Release();
                }
            });

            await Task.WhenAll(downloadTasks);
        }
        catch
        {
            foreach (var part in partPaths)
            {
                try
                {
                    if (File.Exists(part)) File.Delete(part);
                }
                catch { }
            }
            throw;
        }

        item.OutputFilePaths = targetPaths.Where(File.Exists).ToList();
        var finalSizeText = totalBytesDownloadedAcrossAll > 0 
            ? FormatBytes(totalBytesDownloadedAcrossAll) 
            : $"{totalFiles} file";
        onProgress(100.0, "0 B/dtk", "Selesai", finalSizeText);
        return targetPaths.Length > 0 ? targetPaths[0] : null;
    }

    private async Task<string?> DownloadDirectSingleItemAsync(
        DownloadItem item,
        string downloadDir,
        string cleanTitle,
        Action<double, string, string, string> onProgress,
        CancellationToken ct)
    {
        var fileUrl = item.DirectDownloadUrls[0];
        var ext = ResolveDirectExtension(fileUrl, item.Extension);
        string fileName = $"{cleanTitle}.{ext}";
        string targetPath = Path.Combine(downloadDir, fileName);
        int collisionIdx = 1;
        while (File.Exists(targetPath))
        {
            fileName = $"{cleanTitle} ({collisionIdx}).{ext}";
            targetPath = Path.Combine(downloadDir, fileName);
            collisionIdx++;
        }

        string tempPartPath = targetPath + ".part";
        onProgress(0.0, "0 KB/dtk", "--", "--");

        try
        {
            // Kirim probe untuk memeriksa ukuran file dan dukungan header Range
            using var probeReq = new HttpRequestMessage(HttpMethod.Get, fileUrl);
            AddRefererHeader(probeReq, item.Platform);
            probeReq.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 0);

            HttpResponseMessage? probeResp = null;
            try
            {
                probeResp = await DirectHttpClient.SendAsync(probeReq, HttpCompletionOption.ResponseHeadersRead, ct);
            }
            catch
            {
                probeResp = null;
            }

            long totalBytes = -1L;
            bool supportsRange = false;

            if (probeResp != null)
            {
                using (probeResp)
                {
                    if (probeResp.StatusCode == System.Net.HttpStatusCode.PartialContent &&
                        probeResp.Content.Headers.ContentRange?.Length.HasValue == true)
                    {
                        totalBytes = probeResp.Content.Headers.ContentRange.Length.Value;
                        supportsRange = true;
                    }
                    else if (probeResp.IsSuccessStatusCode)
                    {
                        totalBytes = probeResp.Content.Headers.ContentLength ?? -1L;
                        if (probeResp.Headers.AcceptRanges.Contains("bytes") && totalBytes > 0)
                        {
                            supportsRange = true;
                        }
                    }
                }
            }

            // Unduh segmented multi-part (IDM-style) jika berkas >= 3 MB dan server mendukung Range
            if (supportsRange && totalBytes >= 3 * 1024 * 1024)
            {
                try
                {
                    await DownloadDirectSegmentedRangeAsync(fileUrl, tempPartPath, totalBytes, item.Platform, onProgress, ct);
                }
                catch when (!ct.IsCancellationRequested)
                {
                    // Fallback mulus ke single stream jika multi-part koneksi terganggu
                    await DownloadDirectSingleStreamAsync(fileUrl, tempPartPath, totalBytes, item.Platform, onProgress, ct);
                }
            }
            else
            {
                await DownloadDirectSingleStreamAsync(fileUrl, tempPartPath, totalBytes, item.Platform, onProgress, ct);
            }

            if (File.Exists(tempPartPath))
            {
                targetPath = AutoAdjustExtensionFromTempFile(tempPartPath, targetPath);
                File.Move(tempPartPath, targetPath, overwrite: true);
            }

            if (File.Exists(targetPath))
            {
                item.OutputFilePaths = [ targetPath ];
            }

            onProgress(100.0, "0 B/dtk", "Selesai", totalBytes > 0 ? FormatBytes(totalBytes) : "1 file");
            return targetPath;
        }
        catch
        {
            try
            {
                if (File.Exists(tempPartPath)) File.Delete(tempPartPath);
            }
            catch { }
            throw;
        }
    }

    private static async Task DownloadDirectSegmentedRangeAsync(
        string fileUrl,
        string tempPartPath,
        long totalBytes,
        PlatformType platform,
        Action<double, string, string, string> onProgress,
        CancellationToken ct)
    {
        // 4 hingga 8 segmen koneksi paralel bergantung ukuran berkas
        int chunkCount = totalBytes >= 20 * 1024 * 1024 ? 8 : (totalBytes >= 8 * 1024 * 1024 ? 6 : 4);
        long chunkSize = (totalBytes + chunkCount - 1) / chunkCount;

        // Alokasikan ukuran berkas di disk di muka untuk performa I/O maksimal tanpa fragmentasi
        await using (var fs = new FileStream(tempPartPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite, 4096, useAsync: true))
        {
            fs.SetLength(totalBytes);
        }

        // Buka SafeFileHandle untuk penulisan paralel RandomAccess asinkron tanpa lock
        using var fileHandle = File.OpenHandle(tempPartPath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite, FileOptions.Asynchronous);

        var overallSw = Stopwatch.StartNew();
        long totalBytesRead = 0;
        long lastUiUpdateMs = 0;

        void ReportProgress(bool force = false)
        {
            var nowMs = overallSw.ElapsedMilliseconds;
            if (!force && nowMs - lastUiUpdateMs < 100) return;
            lastUiUpdateMs = nowMs;

            var elapsedSec = overallSw.Elapsed.TotalSeconds + 0.001;
            var read = Interlocked.Read(ref totalBytesRead);
            var speedBytesPerSec = read / elapsedSec;
            var speedText = FormatSpeed(speedBytesPerSec);

            var pct = totalBytes > 0 ? Math.Clamp(read * 100.0 / totalBytes, 0.0, 99.0) : 50.0;
            var remaining = Math.Max(0, totalBytes - read);
            var etaSec = speedBytesPerSec > 0 ? remaining / speedBytesPerSec : 0;
            var etaText = etaSec > 0 ? $"{Math.Round(etaSec)} dtk lagi" : "--";
            var sizeText = FormatBytes(read);

            onProgress(pct, speedText, etaText, sizeText);
        }

        var chunkTasks = Enumerable.Range(0, chunkCount).Select(async chunkIndex =>
        {
            long start = chunkIndex * chunkSize;
            long end = Math.Min(totalBytes - 1, (chunkIndex + 1) * chunkSize - 1);
            if (start > end) return;

            HttpResponseMessage? chunkResp = null;
            for (int tryCount = 1; tryCount <= 3; tryCount++)
            {
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, fileUrl);
                    AddRefererHeader(req, platform);
                    req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(start, end);

                    chunkResp = await DirectHttpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                    if (chunkResp.StatusCode == System.Net.HttpStatusCode.PartialContent || chunkResp.IsSuccessStatusCode)
                    {
                        break;
                    }
                    chunkResp.Dispose();
                    chunkResp = null;
                }
                catch when (tryCount < 3 && !ct.IsCancellationRequested)
                {
                    chunkResp?.Dispose();
                    chunkResp = null;
                    await Task.Delay(1000 * tryCount, ct);
                }
            }

            if (chunkResp is null)
            {
                throw new InvalidOperationException($"Gagal mengunduh segmen {chunkIndex + 1} dari {chunkCount}.");
            }

            using (chunkResp)
            {
                var buffer = new byte[262144]; // Buffer 256 KB
                await using var stream = await chunkResp.Content.ReadAsStreamAsync(ct);
                long currentFileOffset = start;

                int read;
                while ((read = await stream.ReadAsync(buffer, 0, buffer.Length, ct)) > 0)
                {
                    await RandomAccess.WriteAsync(fileHandle, buffer.AsMemory(0, read), currentFileOffset, ct);
                    currentFileOffset += read;
                    Interlocked.Add(ref totalBytesRead, read);
                    ReportProgress();
                }
            }
        });

        await Task.WhenAll(chunkTasks);
        ReportProgress(force: true);
    }

    private static async Task DownloadDirectSingleStreamAsync(
        string fileUrl,
        string tempPartPath,
        long expectedTotalBytes,
        PlatformType platform,
        Action<double, string, string, string> onProgress,
        CancellationToken ct)
    {
        HttpResponseMessage? response = null;
        for (int tryCount = 1; tryCount <= 3; tryCount++)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, fileUrl);
                AddRefererHeader(req, platform);
                response = await DirectHttpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                response.EnsureSuccessStatusCode();
                break;
            }
            catch when (tryCount < 3 && !ct.IsCancellationRequested)
            {
                response?.Dispose();
                response = null;
                await Task.Delay(1000 * tryCount, ct);
            }
        }

        if (response is null)
        {
            throw new InvalidOperationException("Gagal mengunduh berkas. Periksa koneksi internet Anda.");
        }

        using (response)
        {
            var totalBytes = response.Content.Headers.ContentLength ?? expectedTotalBytes;
            var sw = Stopwatch.StartNew();
            long totalRead = 0;
            long lastUpdateMs = 0;
            var buffer = new byte[262144]; // Buffer 256 KB

            await using (var contentStream = await response.Content.ReadAsStreamAsync(ct))
            await using (var fs = new FileStream(tempPartPath, FileMode.Create, FileAccess.Write, FileShare.None, 262144, true))
            {
                int read;
                while ((read = await contentStream.ReadAsync(buffer, 0, buffer.Length, ct)) > 0)
                {
                    await fs.WriteAsync(buffer.AsMemory(0, read), ct);
                    totalRead += read;

                    var elapsed = sw.ElapsedMilliseconds;
                    if (elapsed - lastUpdateMs >= 100 || read == 0)
                    {
                        lastUpdateMs = elapsed;
                        var pct = totalBytes > 0 ? (totalRead * 100.0 / totalBytes) : 50.0;
                        var speedBytesPerSec = totalRead / (sw.Elapsed.TotalSeconds + 0.001);
                        var speedText = FormatSpeed(speedBytesPerSec);

                        var remainingBytes = totalBytes > 0 ? (totalBytes - totalRead) : 0;
                        var etaSec = speedBytesPerSec > 0 && remainingBytes > 0 ? remainingBytes / speedBytesPerSec : 0;
                        var etaText = etaSec > 0 ? $"{Math.Round(etaSec)} dtk lagi" : "--";
                        var totalBytesText = totalBytes > 0 ? FormatBytes(totalBytes) : FormatBytes(totalRead);

                        onProgress(Math.Min(99.0, pct), speedText, etaText, totalBytesText);
                    }
                }
            }
        }
    }

    private static string AutoAdjustExtensionFromTempFile(string tempPartPath, string currentTargetPath)
    {
        try
        {
            if (!File.Exists(tempPartPath)) return currentTargetPath;
            using var fs = new FileStream(tempPartPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var header = new byte[Math.Min(64, (int)fs.Length)];
            var read = fs.Read(header, 0, header.Length);
            if (read < 4) return currentTargetPath;

            var detected = FileVerifierService.DetectActualFormat(header);
            if (!string.IsNullOrEmpty(detected))
            {
                var curExt = Path.GetExtension(currentTargetPath).TrimStart('.').ToLowerInvariant();
                if (!string.Equals(curExt, detected, StringComparison.OrdinalIgnoreCase))
                {
                    return Path.ChangeExtension(currentTargetPath, "." + detected);
                }
            }
        }
        catch { }
        return currentTargetPath;
    }

    private static string ResolveDirectExtension(string fileUrl, string defaultExtension)
    {
        var ext = defaultExtension;
        if (fileUrl.Contains(".mp4", StringComparison.OrdinalIgnoreCase) ||
            fileUrl.Contains("mime_type=video", StringComparison.OrdinalIgnoreCase))
        {
            ext = "mp4";
        }
        else if (fileUrl.Contains(".webp", StringComparison.OrdinalIgnoreCase) || fileUrl.Contains("dst-webp", StringComparison.OrdinalIgnoreCase) || fileUrl.Contains("format=webp", StringComparison.OrdinalIgnoreCase))
        {
            ext = "webp";
        }
        else if (fileUrl.Contains(".png", StringComparison.OrdinalIgnoreCase))
        {
            ext = "png";
        }
        else if (fileUrl.Contains(".jpg", StringComparison.OrdinalIgnoreCase) || fileUrl.Contains(".jpeg", StringComparison.OrdinalIgnoreCase) || fileUrl.Contains("dst-jpg", StringComparison.OrdinalIgnoreCase))
        {
            ext = "jpg";
        }
        else if (fileUrl.Contains("/v/t16/", StringComparison.OrdinalIgnoreCase) ||
                 fileUrl.Contains("/v/t2/", StringComparison.OrdinalIgnoreCase) ||
                 fileUrl.Contains("/t50.", StringComparison.OrdinalIgnoreCase))
        {
            ext = "mp4";
        }
        else if (string.IsNullOrWhiteSpace(ext) || ext.Contains('/'))
        {
            ext = "jpg";
        }
        return ext.TrimStart('.');
    }

    private static void AddRefererHeader(HttpRequestMessage req, PlatformType platform)
    {
        if (platform == PlatformType.TikTok)
        {
            req.Headers.TryAddWithoutValidation("Referer", "https://www.tiktok.com/");
        }
        else if (platform == PlatformType.Instagram)
        {
            req.Headers.TryAddWithoutValidation("Referer", "https://www.instagram.com/");
        }
        else if (platform == PlatformType.X)
        {
            req.Headers.TryAddWithoutValidation("Referer", "https://x.com/");
        }
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{(bytes / 1024.0):F1} KB";
        return $"{(bytes / (1024.0 * 1024.0)):F2} MB";
    }

    private static string FormatSpeed(double bytesPerSec)
    {
        if (bytesPerSec < 1024) return $"{bytesPerSec:F0} B/dtk";
        if (bytesPerSec < 1024 * 1024) return $"{(bytesPerSec / 1024.0):F1} KB/dtk";
        return $"{(bytesPerSec / (1024.0 * 1024.0)):F2} MB/dtk";
    }

    private static string? FindLatestFileInDirectory(string dir)
    {
        try
        {
            var dirInfo = new DirectoryInfo(dir);
            var latest = dirInfo.GetFiles()
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .FirstOrDefault();
            return latest?.FullName;
        }
        catch
        {
            return null;
        }
    }

    public async Task<InstagramProfileMetadata> GetInstagramProfileMetadataAsync(
        string urlOrUsername, 
        string? sessionId = null, 
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            var savedSession = storageService.GetSettings().InstagramSessionId;
            if (!string.IsNullOrWhiteSpace(savedSession))
            {
                sessionId = savedSession;
            }
        }

        // Ekstraksi Profil Instagram via JavaScript Engine (WebView2 In-Browser JS + GraphQL Relay) sebagai ENGINE UTAMA
        try
        {
            var jsResult = await jsEngineService.ExtractInstagramProfileAsync(urlOrUsername, sessionId, 100, ct);
            if (jsResult != null && !string.IsNullOrEmpty(jsResult.Username))
            {
                Console.WriteLine($"[YtDlpEngine] Successfully extracted Instagram profile: {jsResult.Username} ({jsResult.Items.Count} items total)");
                return jsResult;
            }
        }
        catch (Exception jsEx)
        {
            Console.WriteLine($"[YtDlpEngine] JavaScript Engine notice for profile: {jsEx.Message}");
            throw;
        }

        throw new InvalidOperationException("Gagal mengambil data profil Instagram. Pastikan akun bersifat publik atau hubungkan sesi Instagram di Pengaturan.");
    }

    public async Task<(List<ProfileMediaItem> Items, string? NextCursor, bool HasMore)> GetMoreInstagramProfileItemsAsync(
        string urlOrUsername,
        string? userId,
        string nextCursor,
        string? sessionId = null,
        int count = 33,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            var savedSession = storageService.GetSettings().InstagramSessionId;
            if (!string.IsNullOrWhiteSpace(savedSession))
            {
                sessionId = savedSession;
            }
        }

        return await jsEngineService.LoadMoreInstagramProfileAsync(urlOrUsername, userId, nextCursor, sessionId, count, ct);
    }

    public async Task<TikTokProfileMetadata> GetTikTokProfileMetadataAsync(
        string urlOrUsername, 
        string? sessionId = null, 
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            var savedSession = storageService.GetSettings().TikTokSessionId;
            if (!string.IsNullOrWhiteSpace(savedSession))
            {
                sessionId = savedSession;
            }
        }

        return await _tikTokScraperEngine.ExtractProfileAsync(urlOrUsername, sessionId, ct);
    }

    public async IAsyncEnumerable<ProfileMediaItem> StreamTikTokProfileItemsAsync(
        string urlOrUsername, 
        int startIndex, 
        string? secUid = null, 
        string? sessionId = null, 
        int? maxCount = null,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(urlOrUsername))
        {
            yield break;
        }

        if (string.IsNullOrWhiteSpace(sessionId))
        {
            var savedSession = storageService.GetSettings().TikTokSessionId;
            if (!string.IsNullOrWhiteSpace(savedSession))
            {
                sessionId = savedSession;
            }
        }

        await foreach (var item in _tikTokScraperEngine.StreamProfileItemsAsync(urlOrUsername, startIndex, secUid, sessionId, maxCount, ct))
        {
            yield return item;
        }
    }

    public async Task<List<ProfileMediaItem>> GetMoreTikTokProfileItemsAsync(
        string urlOrUsername, 
        int startIndex, 
        int count, 
        string? secUid = null, 
        string? sessionId = null, 
        CancellationToken ct = default)
    {
        var items = new List<ProfileMediaItem>();
        await foreach (var item in StreamTikTokProfileItemsAsync(urlOrUsername, startIndex, secUid, sessionId, count, ct))
        {
            items.Add(item);
        }
        return items;
    }

    public async Task<(List<ProfileMediaItem> Items, string NextCursor, bool HasMore)> LoadMoreTikTokProfileItemsAsync(
        string urlOrUsername,
        string? secUid,
        string? nextCursor,
        int startIndex,
        int count = 30,
        string? sessionId = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            var savedSession = storageService.GetSettings().TikTokSessionId;
            if (!string.IsNullOrWhiteSpace(savedSession))
                sessionId = savedSession;
        }

        return await _tikTokScraperEngine.LoadMoreProfileItemsAsync(
            urlOrUsername,
            secUid,
            nextCursor,
            startIndex,
            count,
            sessionId,
            ct);
    }

    public async Task<List<ProfileMediaItem>> FetchTikTokStoriesAsync(
        string username,
        string authorId,
        string? sessionId = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            var savedSession = storageService.GetSettings().TikTokSessionId;
            if (!string.IsNullOrWhiteSpace(savedSession))
                sessionId = savedSession;
        }

        return await _tikTokScraperEngine.FetchStoriesAsync(username, authorId, sessionId, ct);
    }

    public async Task<MediaMetadata?> ResolveTikTokItemAsync(string url, CancellationToken ct = default)
    {
        return await _tikTokScraperEngine.ExtractMetadataAsync(url, ct);
    }

    private static ProfileMediaItem ParseProfileMediaItem(JsonElement el)
    {
        var catStr = el.TryGetProperty("category", out var cp) ? cp.GetString() ?? "Reels" : "Reels";
        var category = catStr switch
        {
            "Foto" => ProfileMediaCategory.Foto,
            "Story" => ProfileMediaCategory.Story,
            "Highlight" => ProfileMediaCategory.Highlight,
            _ => ProfileMediaCategory.Reels
        };

        DateTime? dt = null;
        if (el.TryGetProperty("date", out var dProp) && DateTime.TryParse(dProp.GetString(), out var parsedDate))
        {
            dt = parsedDate;
        }

        var isCarousel = el.TryGetProperty("is_carousel", out var icp) && icp.GetBoolean();
        var carouselCount = el.TryGetProperty("carousel_count", out var ccp) ? ccp.GetInt32() : 1;
        var carouselUrls = new List<string>();
        if (el.TryGetProperty("carousel_urls", out var cup) && cup.ValueKind == JsonValueKind.Array)
        {
            foreach (var cUrl in cup.EnumerateArray())
            {
                var uStr = cUrl.GetString();
                if (!string.IsNullOrWhiteSpace(uStr))
                {
                    carouselUrls.Add(uStr);
                }
            }
        }

        return new ProfileMediaItem
        {
            Id = el.TryGetProperty("id", out var idp) ? idp.GetString() ?? "" : "",
            Shortcode = el.TryGetProperty("shortcode", out var scp) ? scp.GetString() ?? "" : "",
            Title = el.TryGetProperty("title", out var tp) ? tp.GetString() ?? "" : "",
            ThumbnailUrl = el.TryGetProperty("thumbnail_url", out var thp) ? thp.GetString() ?? "" : "",
            MediaUrl = el.TryGetProperty("media_url", out var mp) ? mp.GetString() ?? "" : "",
            Category = category,
            IsVideo = el.TryGetProperty("is_video", out var ivp) && ivp.GetBoolean(),
            IsCarousel = isCarousel,
            CarouselCount = carouselCount,
            CarouselUrls = carouselUrls,
            IsSelected = false,
            CreatedAt = dt
        };
    }
}
