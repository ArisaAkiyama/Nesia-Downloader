using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using NesiaDownloader.Models;

namespace NesiaDownloader.Services;

public interface IXScraperEngine
{
    Task<MediaMetadata?> ExtractMetadataAsync(string url, CancellationToken ct = default);
    Task<string> ResolveShortUrlAsync(string url, CancellationToken ct = default);
}

public sealed class XScraperEngine : IXScraperEngine
{
    private static readonly HttpClient SharedClient;

    static XScraperEngine()
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(15),
            AutomaticDecompression = DecompressionMethods.All,
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(6)
        };

        SharedClient = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(10)
        };
        SharedClient.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36");
        SharedClient.DefaultRequestHeaders.Add("Accept", "application/json, text/plain, */*");
        SharedClient.DefaultRequestHeaders.Add("Accept-Language", "id-ID,id;q=0.9,en-US;q=0.8,en;q=0.7");
    }

    public async Task<string> ResolveShortUrlAsync(string url, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url)) return url;
        var trimmed = url.Trim();

        if (!trimmed.Contains("t.co/", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        try
        {
            var currentUrl = trimmed;
            for (int hop = 0; hop < 5; hop++)
            {
                using var req = new HttpRequestMessage(HttpMethod.Head, currentUrl);
                using var resp = await SharedClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);

                if (resp.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or (HttpStatusCode)308)
                {
                    var location = resp.Headers.Location;
                    if (location != null)
                    {
                        var nextUrl = location.IsAbsoluteUri ? location.ToString() : new Uri(new Uri(currentUrl), location).ToString();
                        currentUrl = nextUrl;
                        if (currentUrl.Contains("status/", StringComparison.OrdinalIgnoreCase))
                        {
                            return currentUrl;
                        }
                    }
                    else
                    {
                        break;
                    }
                }
                else
                {
                    break;
                }
            }
            return currentUrl;
        }
        catch
        {
            return trimmed;
        }
    }

    public async Task<MediaMetadata?> ExtractMetadataAsync(string url, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;

        // 1. Resolusi shortlink t.co jika perlu
        var resolvedUrl = await ResolveShortUrlAsync(url, ct);

        // 2. Ekstraksi status ID
        var statusId = ExtractStatusId(resolvedUrl);
        if (string.IsNullOrWhiteSpace(statusId)) return null;

        // 3. Primary extraction via FxTwitter REST API (~100-250ms)
        try
        {
            var fxMeta = await ExtractViaFxTwitterAsync(statusId, resolvedUrl, ct);
            if (fxMeta != null && (fxMeta.DirectDownloadUrls.Count > 0 || fxMeta.CarouselItems.Count > 0))
            {
                return fxMeta;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[XScraperEngine] FxTwitter note: {ex.Message}");
        }

        // 4. Secondary fallback via VxTwitter REST API (~200ms)
        try
        {
            var vxMeta = await ExtractViaVxTwitterAsync(statusId, resolvedUrl, ct);
            if (vxMeta != null && (vxMeta.DirectDownloadUrls.Count > 0 || vxMeta.CarouselItems.Count > 0))
            {
                return vxMeta;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[XScraperEngine] VxTwitter note: {ex.Message}");
        }

        return null;
    }

    private static string? ExtractStatusId(string url)
    {
        var clean = url.Trim();
        if (Regex.IsMatch(clean, @"^\d{5,25}$")) return clean;
        var m = Regex.Match(clean, @"(?:status|statuses)/(\d+)", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : null;
    }

    public static string FormatImageUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "";
        var clean = url.Trim();
        if (!clean.Contains("pbs.twimg.com/media/")) return clean;

        if (clean.Contains("?name="))
        {
            return Regex.Replace(clean, @"\?name=[^&]+", "?name=orig");
        }
        if (clean.Contains("&name="))
        {
            return Regex.Replace(clean, @"&name=[^&]+", "&name=orig");
        }

        var delimiter = clean.Contains('?') ? "&" : "?";
        return $"{clean}{delimiter}name=orig";
    }

    private static async Task<MediaMetadata?> ExtractViaFxTwitterAsync(string statusId, string originalUrl, CancellationToken ct)
    {
        var apiUrl = $"https://api.fxtwitter.com/status/{statusId}";
        using var req = new HttpRequestMessage(HttpMethod.Get, apiUrl);
        using var resp = await SharedClient.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct);
        if (!resp.IsSuccessStatusCode) return null;

        var json = await resp.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        if (root.TryGetProperty("code", out var cp) && cp.GetInt32() != 200) return null;

        JsonElement tweet = default;
        if (root.TryGetProperty("tweet", out var tp)) tweet = tp;
        else if (root.TryGetProperty("status", out var sp)) tweet = sp;
        else return null;

        var text = tweet.TryGetProperty("text", out var textProp) ? textProp.GetString()?.Trim() ?? "" : "";
        var authorObj = tweet.TryGetProperty("author", out var authProp) ? authProp : default;
        var screenName = authorObj.ValueKind == JsonValueKind.Object && authorObj.TryGetProperty("screen_name", out var snProp) ? snProp.GetString() : "";
        var name = authorObj.ValueKind == JsonValueKind.Object && authorObj.TryGetProperty("name", out var nmProp) ? nmProp.GetString() ?? "X Creator" : "X Creator";
        var authorHandle = !string.IsNullOrWhiteSpace(screenName) ? $"@{screenName}" : name;

        var firstLine = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        var title = !string.IsNullOrWhiteSpace(firstLine) 
            ? (firstLine.Length > 120 ? firstLine[..120].Trim() : firstLine)
            : $"Cuitan oleh {authorHandle}";

        var media = tweet.TryGetProperty("media", out var mProp) ? mProp : default;
        var photos = new List<string>();
        var videos = new List<(string url, string thumb, string type)>();

        if (media.ValueKind == JsonValueKind.Object)
        {
            if (media.TryGetProperty("photos", out var pArray) && pArray.ValueKind == JsonValueKind.Array)
            {
                foreach (var p in pArray.EnumerateArray())
                {
                    var u = p.TryGetProperty("url", out var up) ? up.GetString() : null;
                    if (!string.IsNullOrEmpty(u)) photos.Add(FormatImageUrl(u));
                }
            }

            if (media.TryGetProperty("videos", out var vArray) && vArray.ValueKind == JsonValueKind.Array)
            {
                foreach (var v in vArray.EnumerateArray())
                {
                    var u = v.TryGetProperty("url", out var up) ? up.GetString() : null;
                    var th = v.TryGetProperty("thumbnail_url", out var tp2) ? tp2.GetString() : "";
                    var t = v.TryGetProperty("type", out var typ) ? typ.GetString() ?? "video" : "video";
                    if (!string.IsNullOrEmpty(u)) videos.Add((u, th ?? "", t));
                }
            }

            if (photos.Count == 0 && videos.Count == 0 && media.TryGetProperty("all", out var allArray) && allArray.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in allArray.EnumerateArray())
                {
                    var mType = item.TryGetProperty("type", out var mt) ? mt.GetString() : "";
                    var u = item.TryGetProperty("url", out var up) ? up.GetString() : null;
                    if (string.IsNullOrEmpty(u)) continue;

                    if (mType == "photo")
                    {
                        photos.Add(FormatImageUrl(u));
                    }
                    else if (mType is "video" or "gif")
                    {
                        var th = item.TryGetProperty("thumbnail_url", out var tp3) ? tp3.GetString() : "";
                        videos.Add((u, th ?? "", mType));
                    }
                }
            }
        }

        if (photos.Count == 0 && videos.Count == 0) return null;

        var totalMediaCount = photos.Count + videos.Count;
        bool isMultiMedia = totalMediaCount > 1;
        bool hasVideo = videos.Count > 0;
        bool isPureVideo = hasVideo && photos.Count == 0 && videos.Count == 1;

        var carouselItems = new List<CarouselMediaItem>();
        var directDownloadUrls = new List<string>();
        string thumbnail = "";
        string contentType = "Postingan";

        if (isPureVideo)
        {
            var vid = videos[0];
            bool isGif = vid.type == "gif" || (tweet.TryGetProperty("twitter_card", out var tc) && tc.GetString() == "animated_gif");
            contentType = isGif ? "GIF" : "Video";
            thumbnail = !string.IsNullOrEmpty(vid.thumb) ? vid.thumb : (photos.Count > 0 ? photos[0] : "");
            directDownloadUrls.Add(vid.url);
        }
        else if (photos.Count == 1 && videos.Count == 0)
        {
            contentType = "Foto";
            thumbnail = photos[0];
            directDownloadUrls.Add(photos[0]);
        }
        else
        {
            // Galeri Foto / Carousel / Mixed Media
            contentType = isMultiMedia ? "Carousel" : (hasVideo ? "Video" : "Foto");
            int idx = 1;

            foreach (var pUrl in photos)
            {
                directDownloadUrls.Add(pUrl);
                carouselItems.Add(new CarouselMediaItem
                {
                    Index = idx++,
                    ThumbnailUrl = pUrl,
                    MediaUrl = pUrl,
                    IsVideo = false,
                    IsSelected = true
                });
            }

            foreach (var vid in videos)
            {
                directDownloadUrls.Add(vid.url);
                carouselItems.Add(new CarouselMediaItem
                {
                    Index = idx++,
                    ThumbnailUrl = !string.IsNullOrEmpty(vid.thumb) ? vid.thumb : (photos.Count > 0 ? photos[0] : ""),
                    MediaUrl = vid.url,
                    IsVideo = true,
                    IsSelected = true
                });
            }

            thumbnail = carouselItems[0].ThumbnailUrl;
        }

        var meta = new MediaMetadata
        {
            Url = originalUrl,
            Platform = PlatformType.X,
            Title = title,
            Author = authorHandle,
            ThumbnailUrl = thumbnail,
            ContentType = contentType,
            IsCarousel = isMultiMedia,
            CarouselItems = carouselItems,
            DirectDownloadUrls = directDownloadUrls,
            SelectedFormat = hasVideo && !isMultiMedia ? "Video" : "Foto",
            SelectedQuality = hasVideo && !isMultiMedia ? "1080p (Terbaik)" : "Terbaik (Resolusi Asli)",
            WithoutWatermark = true,
            RawJson = json
        };

        if (hasVideo)
        {
            meta.AvailableOptions.Add(new MediaOption { Id = "1080p", Label = "1080p (Terbaik)", Resolution = "1080p" });
            meta.AvailableOptions.Add(new MediaOption { Id = "720p", Label = "720p (Sedang)", Resolution = "720p" });
            meta.AvailableOptions.Add(new MediaOption { Id = "480p", Label = "480p (Hemat data)", Resolution = "480p" });
            meta.AvailableOptions.Add(new MediaOption { Id = "audio", Label = "Audio Asli (MP3/AAC)", Extension = "mp3", IsAudioOnly = true });
        }
        else
        {
            meta.AvailableOptions.Add(new MediaOption { Id = "best", Label = "Terbaik (Resolusi Asli)", Resolution = "Original" });
            meta.AvailableOptions.Add(new MediaOption { Id = "medium", Label = "Sedang", Resolution = "Medium" });
            meta.AvailableOptions.Add(new MediaOption { Id = "low", Label = "Hemat data", Resolution = "Low" });
        }

        return meta;
    }

    private static async Task<MediaMetadata?> ExtractViaVxTwitterAsync(string statusId, string originalUrl, CancellationToken ct)
    {
        var apiUrl = $"https://api.vxtwitter.com/status/{statusId}";
        using var req = new HttpRequestMessage(HttpMethod.Get, apiUrl);
        using var resp = await SharedClient.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct);
        if (!resp.IsSuccessStatusCode) return null;

        var json = await resp.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var text = root.TryGetProperty("text", out var tp) ? tp.GetString()?.Trim() ?? "" : "";
        var userName = root.TryGetProperty("user_name", out var unp) ? unp.GetString() ?? "X Creator" : "X Creator";
        var userScreenName = root.TryGetProperty("user_screen_name", out var usnp) ? usnp.GetString() : "";
        var authorHandle = !string.IsNullOrWhiteSpace(userScreenName) ? $"@{userScreenName}" : userName;

        var firstLine = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        var title = !string.IsNullOrWhiteSpace(firstLine) 
            ? (firstLine.Length > 120 ? firstLine[..120].Trim() : firstLine)
            : $"Cuitan oleh {authorHandle}";

        var photos = new List<string>();
        var videos = new List<(string url, string thumb, string type)>();

        if (root.TryGetProperty("media_extended", out var meProp) && meProp.ValueKind == JsonValueKind.Array)
        {
            foreach (var m in meProp.EnumerateArray())
            {
                var type = m.TryGetProperty("type", out var typ) ? typ.GetString() : "";
                var u = m.TryGetProperty("url", out var up) ? up.GetString() : null;
                var th = m.TryGetProperty("thumbnail_url", out var thp) ? thp.GetString() : "";
                if (string.IsNullOrEmpty(u)) continue;

                if (type is "image" or "photo")
                {
                    photos.Add(FormatImageUrl(u));
                }
                else if (type is "video" or "gif")
                {
                    videos.Add((u, th ?? "", type));
                }
            }
        }
        else if (root.TryGetProperty("mediaURLs", out var muProp) && muProp.ValueKind == JsonValueKind.Array)
        {
            foreach (var m in muProp.EnumerateArray())
            {
                var u = m.GetString();
                if (!string.IsNullOrEmpty(u)) photos.Add(FormatImageUrl(u));
            }
        }

        if (photos.Count == 0 && videos.Count == 0) return null;

        var totalMediaCount = photos.Count + videos.Count;
        bool isMultiMedia = totalMediaCount > 1;
        bool hasVideo = videos.Count > 0;
        bool isPureVideo = hasVideo && photos.Count == 0 && videos.Count == 1;

        var carouselItems = new List<CarouselMediaItem>();
        var directDownloadUrls = new List<string>();
        string thumbnail = "";
        string contentType = "Postingan";

        if (isPureVideo)
        {
            var vid = videos[0];
            contentType = vid.type == "gif" ? "GIF" : "Video";
            thumbnail = !string.IsNullOrEmpty(vid.thumb) ? vid.thumb : (photos.Count > 0 ? photos[0] : "");
            directDownloadUrls.Add(vid.url);
        }
        else if (photos.Count == 1 && videos.Count == 0)
        {
            contentType = "Foto";
            thumbnail = photos[0];
            directDownloadUrls.Add(photos[0]);
        }
        else
        {
            contentType = isMultiMedia ? "Carousel" : (hasVideo ? "Video" : "Foto");
            int idx = 1;

            foreach (var pUrl in photos)
            {
                directDownloadUrls.Add(pUrl);
                carouselItems.Add(new CarouselMediaItem
                {
                    Index = idx++,
                    ThumbnailUrl = pUrl,
                    MediaUrl = pUrl,
                    IsVideo = false,
                    IsSelected = true
                });
            }

            foreach (var vid in videos)
            {
                directDownloadUrls.Add(vid.url);
                carouselItems.Add(new CarouselMediaItem
                {
                    Index = idx++,
                    ThumbnailUrl = !string.IsNullOrEmpty(vid.thumb) ? vid.thumb : (photos.Count > 0 ? photos[0] : ""),
                    MediaUrl = vid.url,
                    IsVideo = true,
                    IsSelected = true
                });
            }

            thumbnail = carouselItems[0].ThumbnailUrl;
        }

        var meta = new MediaMetadata
        {
            Url = originalUrl,
            Platform = PlatformType.X,
            Title = title,
            Author = authorHandle,
            ThumbnailUrl = thumbnail,
            ContentType = contentType,
            IsCarousel = isMultiMedia,
            CarouselItems = carouselItems,
            DirectDownloadUrls = directDownloadUrls,
            SelectedFormat = hasVideo && !isMultiMedia ? "Video" : "Foto",
            SelectedQuality = hasVideo && !isMultiMedia ? "1080p (Terbaik)" : "Terbaik (Resolusi Asli)",
            WithoutWatermark = true,
            RawJson = json
        };

        if (hasVideo)
        {
            meta.AvailableOptions.Add(new MediaOption { Id = "1080p", Label = "1080p (Terbaik)", Resolution = "1080p" });
            meta.AvailableOptions.Add(new MediaOption { Id = "720p", Label = "720p (Sedang)", Resolution = "720p" });
            meta.AvailableOptions.Add(new MediaOption { Id = "480p", Label = "480p (Hemat data)", Resolution = "480p" });
            meta.AvailableOptions.Add(new MediaOption { Id = "audio", Label = "Audio Asli (MP3/AAC)", Extension = "mp3", IsAudioOnly = true });
        }
        else
        {
            meta.AvailableOptions.Add(new MediaOption { Id = "best", Label = "Terbaik (Resolusi Asli)", Resolution = "Original" });
            meta.AvailableOptions.Add(new MediaOption { Id = "medium", Label = "Sedang", Resolution = "Medium" });
        }

        return meta;
    }
}
