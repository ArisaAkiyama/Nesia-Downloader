using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using CliWrap;
using NesiaDownloader.Models;

namespace NesiaDownloader.Services;

public interface ITikTokScraperEngine
{
    Task<MediaMetadata?> ExtractMetadataAsync(string url, CancellationToken ct = default);
    Task<string> ResolveShortUrlAsync(string url, CancellationToken ct = default);
    Task<TikTokProfileMetadata> ExtractProfileAsync(string urlOrUsername, string? sessionId = null, CancellationToken ct = default);
    Task<(List<ProfileMediaItem> Items, string NextCursor, bool HasMore)> LoadMoreProfileItemsAsync(
        string urlOrUsername,
        string? secUid,
        string? nextCursor,
        int startIndex,
        int count = 30,
        string? sessionId = null,
        CancellationToken ct = default);
    IAsyncEnumerable<ProfileMediaItem> StreamProfileItemsAsync(string urlOrUsername, int startIndex, string? secUid = null, string? sessionId = null, int? maxCount = null, CancellationToken ct = default);
    Task<List<ProfileMediaItem>> FetchStoriesAsync(string username, string authorId, string? sessionId = null, CancellationToken ct = default);
}

public sealed class TikTokScraperEngine : ITikTokScraperEngine
{
    private static readonly HttpClient SharedClient;

    static TikTokScraperEngine()
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(15),
            AutomaticDecompression = DecompressionMethods.All,
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(8)
        };

        SharedClient = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(12)
        };
        SharedClient.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36");
        SharedClient.DefaultRequestHeaders.Add("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,image/avif,image/webp,*/*;q=0.8");
        SharedClient.DefaultRequestHeaders.Add("Accept-Language", "id-ID,id;q=0.9,en-US;q=0.8,en;q=0.7");
    }

    public async Task<string> ResolveShortUrlAsync(string url, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url)) return url;
        var trimmed = url.Trim();

        bool isShort = trimmed.Contains("vm.tiktok.com", StringComparison.OrdinalIgnoreCase) ||
                       trimmed.Contains("vt.tiktok.com", StringComparison.OrdinalIgnoreCase) ||
                       trimmed.Contains("tiktok.com/t/", StringComparison.OrdinalIgnoreCase);

        if (!isShort) return trimmed;

        try
        {
            var currentUrl = trimmed;
            for (int hop = 0; hop < 5; hop++)
            {
                using var req = new HttpRequestMessage(HttpMethod.Head, currentUrl);
                req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36");
                
                using var resp = await SharedClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                if (resp.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or (HttpStatusCode)308)
                {
                    var location = resp.Headers.Location;
                    if (location != null)
                    {
                        var nextUrl = location.IsAbsoluteUri ? location.ToString() : new Uri(new Uri(currentUrl), location).ToString();
                        currentUrl = nextUrl;
                        if (currentUrl.Contains("/video/") || currentUrl.Contains("/photo/") || currentUrl.Contains("/story/"))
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

        // 1. Resolusi Short URL jika perlu
        var canonicalUrl = await ResolveShortUrlAsync(url, ct);

        // Bersihkan parameter tracking dari canonical URL
        var mClean = Regex.Match(canonicalUrl, @"(https?://(?:www\.)?tiktok\.com/@[^/]+/(?:photo|video|story)/\d+)", RegexOptions.IgnoreCase);
        var cleanUrl = mClean.Success ? mClean.Groups[1].Value : canonicalUrl;
        bool isPhotoUrl = cleanUrl.Contains("/photo/", StringComparison.OrdinalIgnoreCase);
        bool isStoryUrl = cleanUrl.Contains("/story/", StringComparison.OrdinalIgnoreCase);

        // 1.5. Warm WebView2 Worker fast path when TikTok account is logged in (authentic Chromium runtime + TikTokAccountShield)
        if (TikTokAuthService.HasActiveWebViewSession())
        {
            try
            {
                var warmJson = await TikTokAuthService.ExtractPostInBrowserJsAsync(cleanUrl, ct);
                var warmMeta = ParseWarmPostJson(warmJson, cleanUrl);
                if (warmMeta != null && (!string.IsNullOrEmpty(warmMeta.ThumbnailUrl) || warmMeta.DirectDownloadUrls.Count > 0))
                {
                    return warmMeta;
                }
            }
            catch (InvalidOperationException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[TikTokScraperEngine] WarmWorker post note: {ex.Message}");
            }
        }

        // 2. Coba direct in-process Web Scraping (paling cepat: ~200-350ms)
        try
        {
            var webMeta = await ExtractViaDirectWebAsync(cleanUrl, isPhotoUrl, isStoryUrl, ct);
            if (webMeta != null && (!string.IsNullOrEmpty(webMeta.ThumbnailUrl) || webMeta.DirectDownloadUrls.Count > 0))
            {
                return webMeta;
            }
        }
        catch (InvalidOperationException)
        {
            // Jika terdeteksi story/private, teruskan exception langsung
            throw;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[TikTokScraperEngine] Direct web extraction note: {ex.Message}");
        }

        // 3. Coba direct in-process TikWM API fallback (~300-500ms)
        try
        {
            var tikwmMeta = await ExtractViaTikWmAsync(cleanUrl, isPhotoUrl, ct);
            if (tikwmMeta != null && (!string.IsNullOrEmpty(tikwmMeta.ThumbnailUrl) || tikwmMeta.DirectDownloadUrls.Count > 0))
            {
                return tikwmMeta;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[TikTokScraperEngine] TikWM direct note: {ex.Message}");
        }

        return null;
    }

    private static async Task<MediaMetadata?> ExtractViaDirectWebAsync(string url, bool isPhotoUrl, bool isStoryUrl, CancellationToken ct)
    {
        // Safe Anti-Detection: Never transmit WebView2 account cookies via raw .NET SocketsHttpHandler
        var cookieHeader = TikTokAuthService.HasActiveWebViewSession() ? string.Empty : GetCleanCookieString();

        var uas = new[]
        {
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36",
            "Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Mobile Safari/537.36"
        };

        foreach (var ua in uas)
        {
            try
            {
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                linkedCts.CancelAfter(TimeSpan.FromSeconds(4));

                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.TryAddWithoutValidation("User-Agent", ua);
                req.Headers.TryAddWithoutValidation("Referer", "https://www.tiktok.com/");
                req.Headers.TryAddWithoutValidation("Sec-Fetch-Dest", "document");
                req.Headers.TryAddWithoutValidation("Sec-Fetch-Mode", "navigate");
                req.Headers.TryAddWithoutValidation("Sec-Fetch-Site", "same-origin");
                if (!string.IsNullOrWhiteSpace(cookieHeader))
                {
                    req.Headers.TryAddWithoutValidation("Cookie", cookieHeader);
                }

                using var resp = await SharedClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, linkedCts.Token);
                if (!resp.IsSuccessStatusCode) continue;

                var html = await resp.Content.ReadAsStringAsync(linkedCts.Token);
                if (string.IsNullOrWhiteSpace(html)) continue;

                // 1. Cek __UNIVERSAL_DATA_FOR_REHYDRATION__ (Desktop format)
                var mUniv = Regex.Match(html, @"<script[^>]*id=""__UNIVERSAL_DATA_FOR_REHYDRATION__""[^>]*>(.*?)</script>", RegexOptions.Singleline);
                if (mUniv.Success)
                {
                    var parsed = ParseUniversalData(mUniv.Groups[1].Value, url, isPhotoUrl, isStoryUrl);
                    if (parsed != null) return parsed;
                }

                // 2. Cek api-data (Mobile format)
                var mApi = Regex.Match(html, @"<script[^>]*id=""api-data""[^>]*>(.*?)</script>", RegexOptions.Singleline);
                if (mApi.Success)
                {
                    var parsed = ParseApiData(mApi.Groups[1].Value, url, isPhotoUrl, isStoryUrl);
                    if (parsed != null) return parsed;
                }
            }
            catch (InvalidOperationException)
            {
                throw;
            }
            catch
            {
                // Coba UA berikutnya
            }
        }

        return null;
    }

    private static MediaMetadata? ParseUniversalData(string jsonText, string url, bool isPhotoUrl, bool isStoryUrl)
    {
        try
        {
            using var doc = JsonDocument.Parse(jsonText);
            var root = doc.RootElement;
            if (!root.TryGetProperty("__DEFAULT_SCOPE__", out var scope)) return null;
            if (!scope.TryGetProperty("webapp.video-detail", out var vdetail)) return null;

            if (vdetail.TryGetProperty("statusMsg", out var smProp) && smProp.GetString() == "status_self_see" ||
                (isStoryUrl && vdetail.TryGetProperty("statusCode", out var scProp) && scProp.GetInt32() == 10204))
            {
                throw new InvalidOperationException("This link is a private or 24-hour TikTok Story. Sign in to TikTok in Settings -> Accounts to access Stories.");
            }

            if (!vdetail.TryGetProperty("itemInfo", out var itemInfo)) return null;
            if (!itemInfo.TryGetProperty("itemStruct", out var itemStruct)) return null;

            return ParseItemStruct(itemStruct, url, isPhotoUrl);
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private static MediaMetadata? ParseApiData(string jsonText, string url, bool isPhotoUrl, bool isStoryUrl)
    {
        try
        {
            using var doc = JsonDocument.Parse(jsonText);
            var root = doc.RootElement;
            if (!root.TryGetProperty("videoDetail", out var vdetail)) return null;

            if (vdetail.TryGetProperty("statusMsg", out var smProp) && smProp.GetString() == "status_self_see" ||
                (isStoryUrl && vdetail.TryGetProperty("statusCode", out var scProp) && scProp.GetInt32() == 10204))
            {
                throw new InvalidOperationException("This link is a private or 24-hour TikTok Story. Sign in to TikTok in Settings -> Accounts to access Stories.");
            }

            if (!vdetail.TryGetProperty("itemInfo", out var itemInfo)) return null;
            if (!itemInfo.TryGetProperty("itemStruct", out var itemStruct)) return null;

            return ParseItemStruct(itemStruct, url, isPhotoUrl);
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private static MediaMetadata? ParseItemStruct(JsonElement itemStruct, string url, bool isPhotoUrl)
    {
        var desc = itemStruct.TryGetProperty("desc", out var dp) ? dp.GetString()?.Trim() ?? "" : "";
        var author = "TikTok Creator";
        if (itemStruct.TryGetProperty("author", out var ap))
        {
            var uid = ap.TryGetProperty("uniqueId", out var up) ? up.GetString() : null;
            var nick = ap.TryGetProperty("nickname", out var np) ? np.GetString() : null;
            author = !string.IsNullOrWhiteSpace(uid) ? $"@{uid}" : (!string.IsNullOrWhiteSpace(nick) ? nick : author);
        }

        // Cek mode foto / carousel
        var images = new List<string>();
        if (itemStruct.TryGetProperty("imagePost", out var ip) && ip.TryGetProperty("images", out var imgs) && imgs.ValueKind == JsonValueKind.Array)
        {
            foreach (var img in imgs.EnumerateArray())
            {
                var u = GetImageUrlFromNode(img);
                if (!string.IsNullOrEmpty(u)) images.Add(u);
            }
        }
        else if (itemStruct.TryGetProperty("photomode", out var pm) && pm.TryGetProperty("images", out var pimgs) && pimgs.ValueKind == JsonValueKind.Array)
        {
            foreach (var img in pimgs.EnumerateArray())
            {
                var u = GetImageUrlFromNode(img);
                if (!string.IsNullOrEmpty(u)) images.Add(u);
            }
        }

        bool isPhoto = images.Count > 0 || isPhotoUrl;
        bool isCarousel = images.Count > 1;

        var carouselItems = new List<CarouselMediaItem>();
        var directDownloadUrls = new List<string>();
        string thumbUrl = "";
        bool isVideo = !isPhoto;
        string contentType = isVideo ? "Video" : (isCarousel ? "Carousel" : "Foto");

        if (isPhoto)
        {
            int idx = 1;
            foreach (var imgUrl in images)
            {
                directDownloadUrls.Add(imgUrl);
                carouselItems.Add(new CarouselMediaItem
                {
                    Index = idx++,
                    ThumbnailUrl = imgUrl,
                    MediaUrl = imgUrl,
                    IsVideo = false,
                    IsSelected = true
                });
            }

            if (carouselItems.Count > 0)
            {
                thumbUrl = carouselItems[0].ThumbnailUrl;
            }
            else if (itemStruct.TryGetProperty("video", out var vObj))
            {
                var cover = vObj.TryGetProperty("cover", out var cv) ? cv.GetString() : null;
                var oCover = vObj.TryGetProperty("originCover", out var ocv) ? ocv.GetString() : null;
                thumbUrl = cover ?? oCover ?? "";
                if (!string.IsNullOrEmpty(thumbUrl))
                {
                    directDownloadUrls.Add(thumbUrl);
                    carouselItems.Add(new CarouselMediaItem
                    {
                        Index = 1,
                        ThumbnailUrl = thumbUrl,
                        MediaUrl = thumbUrl,
                        IsVideo = false,
                        IsSelected = true
                    });
                }
            }
        }
        else
        {
            if (itemStruct.TryGetProperty("video", out var vObj))
            {
                var playAddr = vObj.TryGetProperty("playAddr", out var pa) ? pa.GetString() : null;
                var downAddr = vObj.TryGetProperty("downloadAddr", out var da) ? da.GetString() : null;
                var cover = vObj.TryGetProperty("cover", out var cv) ? cv.GetString() : null;
                var oCover = vObj.TryGetProperty("originCover", out var ocv) ? ocv.GetString() : null;

                thumbUrl = cover ?? oCover ?? "";
                var playUrl = downAddr ?? playAddr;
                if (!string.IsNullOrEmpty(playUrl))
                {
                    directDownloadUrls.Add(playUrl);
                }
            }
        }

        // Ambil audio musik jika ada
        string? audioUrl = null;
        if (itemStruct.TryGetProperty("music", out var mObj) && mObj.TryGetProperty("playUrl", out var mpu))
        {
            audioUrl = mpu.GetString();
        }

        var title = !string.IsNullOrWhiteSpace(desc) 
            ? desc 
            : (isCarousel ? $"Carousel ({carouselItems.Count} Files)" : (isPhoto ? "TikTok Photo" : "TikTok Video"));

        var meta = new MediaMetadata
        {
            Url = url,
            Platform = PlatformType.TikTok,
            Title = title,
            Author = author,
            ThumbnailUrl = thumbUrl,
            ContentType = contentType,
            IsCarousel = isCarousel,
            CarouselItems = carouselItems,
            DirectDownloadUrls = directDownloadUrls,
            SelectedFormat = isVideo ? "Video" : "Foto",
            SelectedQuality = isVideo ? "HD MP4" : "Original Quality",
            WithoutWatermark = true,
            AudioUrl = audioUrl,
            RawJson = itemStruct.GetRawText()
        };

        if (isVideo)
        {
            meta.AvailableOptions.Add(new MediaOption { Id = "1080p", Label = "HD MP4", Resolution = "1080p" });
            meta.AvailableOptions.Add(new MediaOption { Id = "720p", Label = "Standard (720p)", Resolution = "720p" });
        }
        else
        {
            meta.AvailableOptions.Add(new MediaOption { Id = "best", Label = "Original Quality", Resolution = "Original" });
            meta.AvailableOptions.Add(new MediaOption { Id = "medium", Label = "Standard", Resolution = "Medium" });
        }

        if (!string.IsNullOrWhiteSpace(audioUrl))
        {
            meta.AvailableOptions.Add(new MediaOption 
            { 
                Id = "audio", 
                Label = "Audio Only (MP3)", 
                Extension = "mp3", 
                IsAudioOnly = true 
            });
        }

        return meta;
    }

    private static string? GetImageUrlFromNode(JsonElement node)
    {
        if (node.TryGetProperty("imageURL", out var iu) && iu.TryGetProperty("urlList", out var ul) && ul.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in ul.EnumerateArray())
            {
                var s = item.GetString();
                if (!string.IsNullOrEmpty(s)) return s;
            }
        }
        if (node.TryGetProperty("displayImage", out var di) && di.TryGetProperty("urlList", out var dul) && dul.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in dul.EnumerateArray())
            {
                var s = item.GetString();
                if (!string.IsNullOrEmpty(s)) return s;
            }
        }
        return null;
    }

    private static async Task<MediaMetadata?> ExtractViaTikWmAsync(string url, bool isPhotoUrl, CancellationToken ct)
    {
        var apiUrl = $"https://www.tikwm.com/api/?url={Uri.EscapeDataString(url)}";
        using var req = new HttpRequestMessage(HttpMethod.Get, apiUrl);
        req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36");
        req.Headers.TryAddWithoutValidation("Accept", "application/json");

        using var resp = await SharedClient.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct);
        if (!resp.IsSuccessStatusCode) return null;

        var json = await resp.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        if (!root.TryGetProperty("code", out var cp) || cp.GetInt32() != 0) return null;
        if (!root.TryGetProperty("data", out var d)) return null;

        var authorInfo = d.TryGetProperty("author", out var ap) ? ap : default;
        var uniqueId = authorInfo.ValueKind == JsonValueKind.Object && authorInfo.TryGetProperty("unique_id", out var up) ? up.GetString() : "";
        var nickname = (authorInfo.ValueKind == JsonValueKind.Object && authorInfo.TryGetProperty("nickname", out var np) ? np.GetString() : null) ?? "TikTok Creator";
        var author = !string.IsNullOrWhiteSpace(uniqueId) ? $"@{uniqueId}" : nickname;

        var title = d.TryGetProperty("title", out var tp) ? tp.GetString()?.Trim() ?? "" : "";
        if (string.IsNullOrWhiteSpace(title)) title = $"TikTok by {author}";

        var images = new List<string>();
        if (d.TryGetProperty("images", out var imgArr) && imgArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var img in imgArr.EnumerateArray())
            {
                var s = img.GetString();
                if (!string.IsNullOrEmpty(s)) images.Add(s);
            }
        }

        bool isPhoto = images.Count > 0 || isPhotoUrl;
        bool isCarousel = images.Count > 1;
        var carouselItems = new List<CarouselMediaItem>();
        var downloadUrls = new List<string>();
        string thumbUrl = "";
        bool isVideo = !isPhoto;
        string contentType = isVideo ? "Video" : (isCarousel ? "Carousel" : "Foto");

        if (isPhoto && images.Count > 0)
        {
            int idx = 1;
            foreach (var imgUrl in images)
            {
                downloadUrls.Add(imgUrl);
                carouselItems.Add(new CarouselMediaItem
                {
                    Index = idx++,
                    ThumbnailUrl = imgUrl,
                    MediaUrl = imgUrl,
                    IsVideo = false,
                    IsSelected = true
                });
            }
            thumbUrl = carouselItems[0].ThumbnailUrl;
        }
        else
        {
            var play = d.TryGetProperty("play", out var pp) ? pp.GetString() : null;
            var hdplay = d.TryGetProperty("hdplay", out var hp) ? hp.GetString() : null;
            var wmplay = d.TryGetProperty("wmplay", out var wp) ? wp.GetString() : null;
            var videoUrl = hdplay ?? play ?? wmplay;
            if (!string.IsNullOrEmpty(videoUrl))
            {
                downloadUrls.Add(videoUrl);
            }

            var cover = d.TryGetProperty("cover", out var cv) ? cv.GetString() : null;
            var originCover = d.TryGetProperty("origin_cover", out var ocv) ? ocv.GetString() : null;
            thumbUrl = cover ?? originCover ?? "";
        }

        string? audioUrl = null;
        if (d.TryGetProperty("music_info", out var mp) && mp.TryGetProperty("play", out var mpp))
        {
            audioUrl = mpp.GetString();
        }

        var meta = new MediaMetadata
        {
            Url = url,
            Platform = PlatformType.TikTok,
            Title = title,
            Author = author,
            ThumbnailUrl = thumbUrl,
            ContentType = contentType,
            IsCarousel = isCarousel,
            CarouselItems = carouselItems,
            DirectDownloadUrls = downloadUrls,
            SelectedFormat = isVideo ? "Video" : "Foto",
            SelectedQuality = isVideo ? "HD MP4" : "Original Quality",
            WithoutWatermark = true,
            AudioUrl = audioUrl,
            RawJson = json
        };

        if (isVideo)
        {
            meta.AvailableOptions.Add(new MediaOption { Id = "1080p", Label = "HD MP4", Resolution = "1080p" });
            meta.AvailableOptions.Add(new MediaOption { Id = "720p", Label = "Standard (720p)", Resolution = "720p" });
        }
        else
        {
            meta.AvailableOptions.Add(new MediaOption { Id = "best", Label = "Original Quality", Resolution = "Original" });
            meta.AvailableOptions.Add(new MediaOption { Id = "medium", Label = "Standard", Resolution = "Medium" });
        }

        if (!string.IsNullOrWhiteSpace(audioUrl))
        {
            meta.AvailableOptions.Add(new MediaOption
            {
                Id = "audio",
                Label = "Audio Only (MP3)",
                Extension = "mp3",
                IsAudioOnly = true
            });
        }

        return meta;
    }

    public static string ExtractUsername(string urlOrUsername)
    {
        if (string.IsNullOrWhiteSpace(urlOrUsername)) return string.Empty;
        var cleaned = urlOrUsername.Trim().TrimEnd('/');
        var m = Regex.Match(cleaned, @"tiktok\.com/@([A-Za-z0-9_.-]+)", RegexOptions.IgnoreCase);
        if (m.Success) return m.Groups[1].Value;
        return cleaned.TrimStart('@');
    }

    public async Task<TikTokProfileMetadata> ExtractProfileAsync(
        string urlOrUsername, 
        string? sessionId = null, 
        CancellationToken ct = default)
    {
        var username = ExtractUsername(urlOrUsername);
        if (string.IsNullOrWhiteSpace(username))
        {
            throw new ArgumentException("Invalid TikTok username.", nameof(urlOrUsername));
        }

        // 0. PRIMARY FAST PATH: Persistent Warm WebView2 Worker when logged in (authentic Chromium runtime + direct MP4/carousel URLs + TikTokAccountShield)
        bool hasWebViewSession = TikTokAuthService.HasActiveWebViewSession();
        if (hasWebViewSession)
        {
            try
            {
                var warmJson = await TikTokAuthService.ExtractProfileInBrowserJsAsync(username, ct);
                var warmProfile = ParseWarmProfileJson(warmJson);
                if (warmProfile != null && (warmProfile.Items.Count > 0 || warmProfile.IsPrivate))
                {
                    Console.WriteLine($"[TikTokScraperEngine] WarmWorker extracted @{warmProfile.Username}: {warmProfile.Items.Count} items (hasMore={warmProfile.HasMore})");
                    return warmProfile;
                }
            }
            catch (InvalidOperationException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[TikTokScraperEngine] WarmWorker profile notice: {ex.Message}");
            }
        }

        var profile = new TikTokProfileMetadata
        {
            Username = username,
            Nickname = username
        };
        string authorId = "";
        // Safe Anti-Detection: Never send WebView2 session cookies through raw .NET HttpClient
        var cookieStr = hasWebViewSession ? string.Empty : GetCleanCookieString(sessionId);

        // 1. Fetch public profile metadata via HTML Universal Data
        try
        {
            var profileUrl = $"https://www.tiktok.com/@{username}";
            using var req = new HttpRequestMessage(HttpMethod.Get, profileUrl);
            req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Mobile Safari/537.36");
            req.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,image/avif,image/webp,*/*;q=0.8");
            req.Headers.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.9");
            req.Headers.TryAddWithoutValidation("Sec-Fetch-Dest", "document");
            req.Headers.TryAddWithoutValidation("Sec-Fetch-Mode", "navigate");
            req.Headers.TryAddWithoutValidation("Sec-Fetch-Site", "none");
            req.Headers.TryAddWithoutValidation("Upgrade-Insecure-Requests", "1");
            if (!string.IsNullOrWhiteSpace(cookieStr))
            {
                req.Headers.TryAddWithoutValidation("Cookie", cookieStr);
            }

            using var resp = await SharedClient.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct);
            if (resp.IsSuccessStatusCode)
            {
                var html = await resp.Content.ReadAsStringAsync(ct);
                if (!string.IsNullOrWhiteSpace(html))
                {
                    var mUniv = Regex.Match(html, @"<script[^>]*id=""__UNIVERSAL_DATA_FOR_REHYDRATION__""[^>]*>(.*?)</script>", RegexOptions.Singleline);
                    if (mUniv.Success)
                    {
                        try
                        {
                            using var doc = JsonDocument.Parse(mUniv.Groups[1].Value);
                            var root = doc.RootElement;
                            if (root.TryGetProperty("__DEFAULT_SCOPE__", out var scope) &&
                                scope.TryGetProperty("webapp.user-detail", out var udetail))
                            {
                                if (udetail.TryGetProperty("userInfo", out var uinfo))
                                {
                                    if (uinfo.TryGetProperty("user", out var uObj))
                                    {
                                        if (uObj.TryGetProperty("uniqueId", out var uid) && !string.IsNullOrWhiteSpace(uid.GetString()))
                                            profile.Username = uid.GetString()!;
                                        if (uObj.TryGetProperty("nickname", out var nn) && !string.IsNullOrWhiteSpace(nn.GetString()))
                                            profile.Nickname = nn.GetString()!;
                                        if (uObj.TryGetProperty("signature", out var sig))
                                            profile.Biography = sig.GetString() ?? "";
                                        if (uObj.TryGetProperty("avatarLarger", out var av) && !string.IsNullOrWhiteSpace(av.GetString()))
                                            profile.AvatarUrl = av.GetString()!;
                                        else if (uObj.TryGetProperty("avatarMedium", out var avm) && !string.IsNullOrWhiteSpace(avm.GetString()))
                                            profile.AvatarUrl = avm.GetString()!;
                                        else if (uObj.TryGetProperty("avatarThumb", out var avt) && !string.IsNullOrWhiteSpace(avt.GetString()))
                                            profile.AvatarUrl = avt.GetString()!;

                                        if (uObj.TryGetProperty("privateAccount", out var pa))
                                            profile.IsPrivate = pa.GetBoolean();
                                        if (uObj.TryGetProperty("verified", out var ver))
                                            profile.IsVerified = ver.GetBoolean();
                                        if (uObj.TryGetProperty("secUid", out var su) && !string.IsNullOrWhiteSpace(su.GetString()))
                                            profile.SecUid = su.GetString()!;
                                        if (uObj.TryGetProperty("id", out var idProp) && !string.IsNullOrWhiteSpace(idProp.GetString()))
                                            authorId = idProp.GetString()!;
                                        else if (uObj.TryGetProperty("uid", out var uidProp) && !string.IsNullOrWhiteSpace(uidProp.GetString()))
                                            authorId = uidProp.GetString()!;
                                        else if (uObj.TryGetProperty("userId", out var uIdProp) && !string.IsNullOrWhiteSpace(uIdProp.GetString()))
                                            authorId = uIdProp.GetString()!;
                                    }

                                    if (uinfo.TryGetProperty("stats", out var stObj))
                                    {
                                        if (stObj.TryGetProperty("followerCount", out var fc)) profile.FollowersCount = fc.GetInt64();
                                        if (stObj.TryGetProperty("followingCount", out var fgc)) profile.FollowingCount = fgc.GetInt64();
                                        if (stObj.TryGetProperty("heart", out var hc)) profile.LikesCount = hc.GetInt64();
                                        else if (stObj.TryGetProperty("heartCount", out var hcc)) profile.LikesCount = hcc.GetInt64();
                                        if (stObj.TryGetProperty("videoCount", out var vc)) profile.VideoCount = vc.GetInt32();
                                    }
                                }
                            }
                        }
                        catch { }
                    }

                    if (string.IsNullOrEmpty(profile.AvatarUrl))
                    {
                        var mOg = Regex.Match(html, @"<meta\s+property=[""']og:image[""']\s+content=[""']([^""']+)[""']", RegexOptions.IgnoreCase);
                        if (mOg.Success) profile.AvatarUrl = WebUtility.HtmlDecode(mOg.Groups[1].Value);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[TikTokScraperEngine] Fetch profile HTML note: {ex.Message}");
        }

        profile.AuthorId = authorId;
        // SAFE ANTI-DETECTION: Stories are fetched strictly ON-DEMAND when user opens the Stories tab.
        profile.StoriesLoaded = false;

        // 2. Fallback initial feed batch (35 posts) via standalone yt-dlp flat playlist stream
        try
        {
            int batchLimit = 35;
            var initialItems = new List<ProfileMediaItem>();
            await foreach (var item in StreamProfileItemsAsync(profile.Username, 1, profile.SecUid, sessionId, batchLimit, ct))
            {
                initialItems.Add(item);
            }

            if (initialItems.Count > 0)
            {
                var existingIds = new HashSet<string>(profile.Items.Select(i => i.Id));
                foreach (var item in initialItems)
                {
                    if (existingIds.Add(item.Id))
                    {
                        profile.Items.Add(item);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[TikTokScraperEngine] Initial feed extraction note: {ex.Message}");
        }

        var feedItemCount = profile.Items.Count(i => i.Category != ProfileMediaCategory.Story);
        profile.HasMore = feedItemCount >= 35 && (profile.VideoCount == 0 || feedItemCount < profile.VideoCount);

        if (hasWebViewSession || !string.IsNullOrWhiteSpace(sessionId) || !string.IsNullOrWhiteSpace(cookieStr))
        {
            profile.HasStoriesOrPinnedAccess = true;
        }

        return profile;
    }

    public async Task<(List<ProfileMediaItem> Items, string NextCursor, bool HasMore)> LoadMoreProfileItemsAsync(
        string urlOrUsername,
        string? secUid,
        string? nextCursor,
        int startIndex,
        int count = 30,
        string? sessionId = null,
        CancellationToken ct = default)
    {
        var username = ExtractUsername(urlOrUsername);
        if (string.IsNullOrWhiteSpace(username))
            return ([], string.Empty, false);

        if (!string.IsNullOrWhiteSpace(nextCursor) &&
            !string.IsNullOrWhiteSpace(secUid) &&
            TikTokAuthService.HasActiveWebViewSession())
        {
            var warmJson = await TikTokAuthService.LoadMoreProfileFeedInBrowserAsync(username, secUid, nextCursor, count, ct);
            if (!string.IsNullOrWhiteSpace(warmJson))
            {
                try
                {
                    using var doc = JsonDocument.Parse(warmJson);
                    var root = doc.RootElement;
                    var parsedItems = new List<ProfileMediaItem>();
                    if (root.TryGetProperty("items", out var itemsEl) && itemsEl.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var el in itemsEl.EnumerateArray())
                        {
                            var it = ParseWarmItemElement(el);
                            if (it != null) parsedItems.Add(it);
                        }
                    }
                    var newCursor = root.TryGetProperty("next_cursor", out var ncProp) ? ncProp.GetString() ?? string.Empty : string.Empty;
                    var hasMore = root.TryGetProperty("has_more", out var hmProp) && hmProp.GetBoolean();
                    if (parsedItems.Count > 0)
                    {
                        return (parsedItems, newCursor, hasMore && !string.IsNullOrWhiteSpace(newCursor));
                    }
                }
                catch { }
            }
        }

        var fallbackItems = new List<ProfileMediaItem>();
        await foreach (var item in StreamProfileItemsAsync(username, startIndex, secUid, sessionId, count, ct))
        {
            fallbackItems.Add(item);
        }

        return (fallbackItems, string.Empty, fallbackItems.Count >= count);
    }

    public async Task<List<ProfileMediaItem>> FetchStoriesAsync(
        string username, 
        string authorId, 
        string? sessionId = null, 
        CancellationToken ct = default)
    {
        var stories = new List<ProfileMediaItem>();
        var seenIds = new HashSet<string>();

        if (TikTokAuthService.HasActiveWebViewSession() && !string.IsNullOrWhiteSpace(authorId))
        {
            var warmJson = await TikTokAuthService.FetchStoriesInBrowserJsAsync(username, authorId, ct);
            if (!string.IsNullOrWhiteSpace(warmJson))
            {
                try
                {
                    using var doc = JsonDocument.Parse(warmJson);
                    if (doc.RootElement.TryGetProperty("items", out var itemsEl) && itemsEl.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var el in itemsEl.EnumerateArray())
                        {
                            var it = ParseWarmItemElement(el);
                            if (it != null && seenIds.Add(it.Id))
                            {
                                it.Category = ProfileMediaCategory.Story;
                                stories.Add(it);
                            }
                        }
                    }
                    return stories;
                }
                catch { }
            }
            // Do not leak WebView2 cookies via raw .NET HttpClient
            return stories;
        }

        var cookieStr = GetCleanCookieString(sessionId);

        var baseParams = new Dictionary<string, string>
        {
            ["aid"] = "1988",
            ["app_language"] = "id-ID",
            ["app_name"] = "tiktok_web",
            ["browser_language"] = "id-ID",
            ["browser_name"] = "Mozilla",
            ["browser_online"] = "true",
            ["browser_platform"] = "Win32",
            ["browser_version"] = "5.0 (Windows)",
            ["channel"] = "tiktok_web",
            ["cookie_enabled"] = "true",
            ["device_id"] = Random.Shared.NextInt64(7000000000000000000, 7999999999999999999).ToString(),
            ["device_platform"] = "web_pc",
            ["focus_state"] = "true",
            ["from_page"] = "user",
            ["history_len"] = "2",
            ["is_fullscreen"] = "false",
            ["is_page_visible"] = "true",
            ["language"] = "id-ID",
            ["os"] = "windows",
            ["priority_region"] = "",
            ["referer"] = $"https://www.tiktok.com/@{username}",
            ["region"] = "ID",
            ["screen_height"] = "1080",
            ["screen_width"] = "1920",
            ["tz_name"] = "Asia/Jakarta",
            ["webcast_language"] = "id-ID",
            ["authorId"] = authorId,
            ["cursor"] = "0",
            ["count"] = "30",
            ["loadBackward"] = "false"
        };

        // 1. Endpoint /api/story/item_list/
        try
        {
            var cursor = "0";
            var hasMore = true;
            var maxPages = 5;

            while (hasMore && maxPages-- > 0)
            {
                baseParams["cursor"] = cursor;
                var qs = string.Join("&", baseParams.Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));
                var url = $"https://www.tiktok.com/api/story/item_list/?{qs}";

                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36");
                req.Headers.TryAddWithoutValidation("Referer", $"https://www.tiktok.com/@{username}");
                req.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
                req.Headers.TryAddWithoutValidation("Sec-Fetch-Dest", "empty");
                req.Headers.TryAddWithoutValidation("Sec-Fetch-Mode", "cors");
                req.Headers.TryAddWithoutValidation("Sec-Fetch-Site", "same-origin");
                if (!string.IsNullOrWhiteSpace(cookieStr))
                {
                    req.Headers.TryAddWithoutValidation("Cookie", cookieStr);
                }

                using var resp = await SharedClient.SendAsync(req, ct);
                if (!resp.IsSuccessStatusCode) break;

                var json = await resp.Content.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.TryGetProperty("itemList", out var itemsProp) && itemsProp.ValueKind == JsonValueKind.Array)
                {
                    foreach (var sItem in itemsProp.EnumerateArray())
                    {
                        var storyItem = ParseStoryItem(sItem, username, seenIds);
                        if (storyItem != null) stories.Add(storyItem);
                    }
                }

                bool hasMoreAfter = root.TryGetProperty("HasMoreAfter", out var hma) && hma.GetBoolean();
                if (hasMoreAfter && root.TryGetProperty("MaxCursor", out var mcProp))
                {
                    var nextCursor = mcProp.ToString();
                    if (!string.IsNullOrEmpty(nextCursor) && nextCursor != cursor)
                    {
                        cursor = nextCursor;
                    }
                    else
                    {
                        hasMore = false;
                    }
                }
                else
                {
                    hasMore = false;
                }
            }
        }
        catch { }

        // 2. Batch fallback jika stories kosong
        if (stories.Count == 0)
        {
            try
            {
                var bParams = new Dictionary<string, string>(baseParams);
                bParams.Remove("authorId");
                bParams.Remove("cursor");
                bParams.Remove("count");
                bParams.Remove("loadBackward");
                bParams["authorIds"] = authorId;
                bParams["storyCallScene"] = "2";

                var bQs = string.Join("&", bParams.Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));
                var bUrl = $"https://www.tiktok.com/api/story/batch/item_list/?{bQs}";

                using var req = new HttpRequestMessage(HttpMethod.Get, bUrl);
                req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36");
                req.Headers.TryAddWithoutValidation("Referer", $"https://www.tiktok.com/@{username}");
                req.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
                if (!string.IsNullOrWhiteSpace(cookieStr))
                {
                    req.Headers.TryAddWithoutValidation("Cookie", cookieStr);
                }

                using var resp = await SharedClient.SendAsync(req, ct);
                if (resp.IsSuccessStatusCode)
                {
                    var json = await resp.Content.ReadAsStringAsync(ct);
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("batchStoryItemLists", out var batchList) && batchList.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var bEntry in batchList.EnumerateArray())
                        {
                            if (bEntry.TryGetProperty("itemList", out var items) && items.ValueKind == JsonValueKind.Array)
                            {
                                foreach (var sItem in items.EnumerateArray())
                                {
                                    var storyItem = ParseStoryItem(sItem, username, seenIds);
                                    if (storyItem != null) stories.Add(storyItem);
                                }
                            }
                        }
                    }
                }
            }
            catch { }
        }

        return stories;
    }

    private static ProfileMediaItem? ParseStoryItem(JsonElement sItem, string username, HashSet<string> seenIds)
    {
        if (!sItem.TryGetProperty("id", out var idProp)) return null;
        var sId = idProp.GetString();
        if (string.IsNullOrEmpty(sId) || !seenIds.Add(sId)) return null;

        DateTime? postDate = null;
        if (sItem.TryGetProperty("createTime", out var ctProp) && ctProp.TryGetInt64(out var ctVal))
        {
            postDate = DateTimeOffset.FromUnixTimeSeconds(ctVal).UtcDateTime;
        }

        var sDesc = sItem.TryGetProperty("desc", out var descProp) ? descProp.GetString()?.Trim() ?? "" : "";
        if (string.IsNullOrWhiteSpace(sDesc))
        {
            sDesc = postDate.HasValue 
                ? $"Story · {postDate.Value:dd MMM HH:mm}" 
                : "TikTok Story";
        }

        bool isImageStory = sItem.TryGetProperty("imagePost", out var imgPost);
        var carouselUrls = new List<string>();
        string thumb = "";

        if (isImageStory && imgPost.TryGetProperty("images", out var imgs) && imgs.ValueKind == JsonValueKind.Array)
        {
            foreach (var img in imgs.EnumerateArray())
            {
                string u = "";
                if (img.TryGetProperty("displayImage", out var disp) && disp.TryGetProperty("urlList", out var dispList) && dispList.ValueKind == JsonValueKind.Array)
                {
                    var first = dispList.EnumerateArray().FirstOrDefault();
                    if (first.ValueKind == JsonValueKind.String) u = first.GetString() ?? "";
                }
                else if (img.TryGetProperty("thumbnail", out var th) && th.TryGetProperty("urlList", out var thList) && thList.ValueKind == JsonValueKind.Array)
                {
                    var first = thList.EnumerateArray().FirstOrDefault();
                    if (first.ValueKind == JsonValueKind.String) u = first.GetString() ?? "";
                }

                if (!string.IsNullOrEmpty(u)) carouselUrls.Add(u);
            }
            if (carouselUrls.Count > 0) thumb = carouselUrls[0];
        }

        if (string.IsNullOrEmpty(thumb) && sItem.TryGetProperty("video", out var vObj))
        {
            if (vObj.TryGetProperty("cover", out var cProp) && !string.IsNullOrWhiteSpace(cProp.GetString()))
                thumb = cProp.GetString()!;
            else if (vObj.TryGetProperty("originCover", out var ocProp) && !string.IsNullOrWhiteSpace(ocProp.GetString()))
                thumb = ocProp.GetString()!;
        }

        var itemUrl = isImageStory 
            ? $"https://www.tiktok.com/@{username}/photo/{sId}" 
            : $"https://www.tiktok.com/@{username}/video/{sId}";

        return new ProfileMediaItem
        {
            Id = sId,
            Shortcode = sId,
            Title = sDesc,
            ThumbnailUrl = thumb,
            MediaUrl = itemUrl,
            Category = ProfileMediaCategory.Story,
            IsVideo = !isImageStory,
            IsCarousel = isImageStory,
            CarouselCount = Math.Max(1, carouselUrls.Count),
            CarouselUrls = carouselUrls,
            CreatedAt = postDate,
            IsSelected = false
        };
    }

    public async IAsyncEnumerable<ProfileMediaItem> StreamProfileItemsAsync(
        string urlOrUsername, 
        int startIndex, 
        string? secUid = null, 
        string? sessionId = null, 
        int? maxCount = null, 
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        var username = ExtractUsername(urlOrUsername);
        if (string.IsNullOrWhiteSpace(username)) yield break;

        var start = Math.Max(1, startIndex);
        var profileUrl = !string.IsNullOrWhiteSpace(secUid) ? $"tiktokuser:{secUid}" : $"https://www.tiktok.com/@{username}";

        var args = new List<string>
        {
            "--flat-playlist",
            "-j",
            "--no-warnings",
            "--force-ipv4",
            "--socket-timeout", "10",
            "--extractor-retries", "2"
        };

        if (maxCount.HasValue && maxCount.Value > 0)
        {
            var end = start + maxCount.Value - 1;
            args.Add("--playlist-items");
            args.Add($"{start}:{end}");
        }
        else if (start > 1)
        {
            args.Add("--playlist-items");
            args.Add($"{start}:");
        }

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

        args.Add(profileUrl);

        var channel = Channel.CreateBounded<string>(new BoundedChannelOptions(100)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleWriter = true,
            SingleReader = true
        });

        var cmd = Cli.Wrap("yt-dlp")
            .WithArguments(args)
            .WithStandardOutputPipe(PipeTarget.ToDelegate(line => channel.Writer.TryWrite(line)))
            .WithStandardErrorPipe(PipeTarget.ToDelegate(err => { }))
            .WithValidation(CommandResultValidation.None);

        var execTask = Task.Run(async () =>
        {
            try
            {
                await cmd.ExecuteAsync(ct);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Console.WriteLine($"[TikTokScraperEngine] yt-dlp execution note: {ex.Message}");
            }
            finally
            {
                channel.Writer.Complete();
            }
        }, ct);

        int idx = start;
        await foreach (var line in channel.Reader.ReadAllAsync(ct))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;

            ProfileMediaItem? item = null;
            try
            {
                using var doc = JsonDocument.Parse(line);
                item = ParseYtDlpEntry(doc.RootElement, username, idx);
            }
            catch { }

            if (item != null)
            {
                yield return item;
                idx++;
            }
        }

        try
        {
            await execTask;
        }
        catch { }
    }

    private static ProfileMediaItem? ParseYtDlpEntry(JsonElement entry, string username, int idx)
    {
        var id = entry.TryGetProperty("id", out var idProp) ? idProp.GetString() ?? $"tt_{idx}" : $"tt_{idx}";

        var thumb = entry.TryGetProperty("thumbnail", out var thProp) && !string.IsNullOrWhiteSpace(thProp.GetString())
            ? thProp.GetString()!
            : "";
        var thumbUrls = new List<string>();
        if (entry.TryGetProperty("thumbnails", out var thsProp) && thsProp.ValueKind == JsonValueKind.Array)
        {
            foreach (var t in thsProp.EnumerateArray())
            {
                if (t.TryGetProperty("url", out var u) && !string.IsNullOrWhiteSpace(u.GetString()))
                {
                    thumbUrls.Add(u.GetString()!);
                }
            }
            if (string.IsNullOrEmpty(thumb) && thumbUrls.Count > 0)
            {
                thumb = thumbUrls[0];
            }
        }

        var rawUrl = entry.TryGetProperty("url", out var urlProp) ? urlProp.GetString() ?? "" : "";
        bool isPhotomode = thumbUrls.Any(u => u.Contains("photomode", StringComparison.OrdinalIgnoreCase)) ||
                           thumb.Contains("photomode", StringComparison.OrdinalIgnoreCase) ||
                           rawUrl.Contains("/photo/", StringComparison.OrdinalIgnoreCase);

        string title = "";
        if (entry.TryGetProperty("description", out var descProp) && !string.IsNullOrWhiteSpace(descProp.GetString()))
        {
            title = descProp.GetString()!.Trim();
        }
        else if (entry.TryGetProperty("title", out var titleProp) && !string.IsNullOrWhiteSpace(titleProp.GetString()))
        {
            title = titleProp.GetString()!.Trim();
        }
        else if (isPhotomode && entry.TryGetProperty("track", out var trProp) && !string.IsNullOrWhiteSpace(trProp.GetString()))
        {
            title = $"Photo Slide · {trProp.GetString()!.Trim()}";
        }
        else
        {
            title = $"Post #{idx}";
        }

        DateTime? postDate = null;
        if (entry.TryGetProperty("timestamp", out var tsProp) && tsProp.TryGetInt64(out var ts))
        {
            postDate = DateTimeOffset.FromUnixTimeSeconds(ts).UtcDateTime;
        }

        var itemUrl = isPhotomode
            ? $"https://www.tiktok.com/@{username}/photo/{id}"
            : (!string.IsNullOrWhiteSpace(rawUrl) ? rawUrl : $"https://www.tiktok.com/@{username}/video/{id}");

        var category = ProfileMediaCategory.Reels;
        if (isPhotomode)
        {
            category = ProfileMediaCategory.Foto;
        }
        else if (rawUrl.Contains("/story/", StringComparison.OrdinalIgnoreCase) || title.Contains("story", StringComparison.OrdinalIgnoreCase))
        {
            category = ProfileMediaCategory.Story;
        }

        return new ProfileMediaItem
        {
            Id = id,
            Shortcode = id,
            Title = title,
            ThumbnailUrl = thumb,
            MediaUrl = itemUrl,
            Category = category,
            IsVideo = !isPhotomode,
            IsCarousel = isPhotomode,
            CarouselCount = 1,
            CreatedAt = postDate,
            IsSelected = false
        };
    }

    private static string GetCleanCookieString(string? sessionId = null)
    {
        var dict = new Dictionary<string, string>();
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var cookiePath = Path.Combine(localAppData, "NesiaDownloader", "cookies_tiktok.txt");
        if (File.Exists(cookiePath))
        {
            try
            {
                foreach (var line in File.ReadAllLines(cookiePath))
                {
                    if (line.StartsWith('#') || string.IsNullOrWhiteSpace(line)) continue;
                    var cols = line.Split('\t');
                    if (cols.Length >= 7 && !string.IsNullOrWhiteSpace(cols[5]) && !string.IsNullOrWhiteSpace(cols[6]))
                    {
                        dict[cols[5]] = cols[6];
                    }
                }
            }
            catch { }
        }

        if (!string.IsNullOrWhiteSpace(sessionId))
        {
            dict["sessionid"] = sessionId;
            dict["sessionid_ss"] = sessionId;
            dict["sid_tt"] = sessionId;
        }

        return string.Join("; ", dict.Select(kv => $"{kv.Key}={kv.Value}"));
    }

    private static TikTokProfileMetadata? ParseWarmProfileJson(string? rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson)) return null;
        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            var root = doc.RootElement;
            if (!root.TryGetProperty("success", out var sProp) || !sProp.GetBoolean())
                return null;
            if (!root.TryGetProperty("profile", out var pEl) || pEl.ValueKind != JsonValueKind.Object)
                return null;

            var profile = new TikTokProfileMetadata
            {
                Username = pEl.TryGetProperty("username", out var u) ? u.GetString() ?? "" : "",
                Nickname = pEl.TryGetProperty("nickname", out var n) ? n.GetString() ?? "" : "",
                Biography = pEl.TryGetProperty("biography", out var b) ? b.GetString() ?? "" : "",
                AvatarUrl = pEl.TryGetProperty("avatar_url", out var a) ? a.GetString() ?? "" : "",
                SecUid = pEl.TryGetProperty("sec_uid", out var su) ? su.GetString() ?? "" : "",
                AuthorId = pEl.TryGetProperty("author_id", out var aid) ? aid.GetString() ?? "" : "",
                FollowersCount = pEl.TryGetProperty("followers_count", out var fc) && fc.TryGetInt64(out var fcVal) ? fcVal : 0,
                FollowingCount = pEl.TryGetProperty("following_count", out var fgc) && fgc.TryGetInt64(out var fgcVal) ? fgcVal : 0,
                LikesCount = pEl.TryGetProperty("likes_count", out var lc) && lc.TryGetInt64(out var lcVal) ? lcVal : 0,
                VideoCount = pEl.TryGetProperty("video_count", out var vc) && vc.TryGetInt32(out var vcVal) ? vcVal : 0,
                IsVerified = pEl.TryGetProperty("is_verified", out var iv) && iv.GetBoolean(),
                IsPrivate = pEl.TryGetProperty("is_private", out var ip) && ip.GetBoolean(),
                HasStoriesOrPinnedAccess = pEl.TryGetProperty("has_session", out var hs) && hs.GetBoolean(),
                StoriesLoaded = false,
                NextCursor = pEl.TryGetProperty("next_cursor", out var nc) ? nc.GetString() ?? "" : "",
                HasMore = pEl.TryGetProperty("has_more", out var hm) && hm.GetBoolean()
            };

            if (pEl.TryGetProperty("items", out var itemsEl) && itemsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in itemsEl.EnumerateArray())
                {
                    var item = ParseWarmItemElement(el);
                    if (item != null) profile.Items.Add(item);
                }
            }

            return profile;
        }
        catch
        {
            return null;
        }
    }

    private static MediaMetadata? ParseWarmPostJson(string? rawJson, string url)
    {
        if (string.IsNullOrWhiteSpace(rawJson)) return null;
        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            var root = doc.RootElement;
            if (!root.TryGetProperty("success", out var sProp) || !sProp.GetBoolean())
                return null;
            if (!root.TryGetProperty("item", out var el) || el.ValueKind != JsonValueKind.Object)
                return null;

            var parsed = ParseWarmItemElement(el);
            if (parsed == null) return null;

            var author = el.TryGetProperty("author", out var aProp) && !string.IsNullOrWhiteSpace(aProp.GetString())
                ? aProp.GetString()!
                : "@tiktok";
            var audioUrl = el.TryGetProperty("audio_url", out var auProp) ? auProp.GetString() : null;

            var directUrls = new List<string>();
            var carouselItems = new List<CarouselMediaItem>();
            bool isVideo = parsed.IsVideo;
            bool isCarousel = parsed.IsCarousel && parsed.CarouselUrls.Count > 1;

            if (!isVideo && parsed.CarouselUrls.Count > 0)
            {
                int idx = 1;
                foreach (var imgUrl in parsed.CarouselUrls)
                {
                    directUrls.Add(imgUrl);
                    carouselItems.Add(new CarouselMediaItem
                    {
                        Index = idx++,
                        ThumbnailUrl = imgUrl,
                        MediaUrl = imgUrl,
                        IsVideo = false,
                        IsSelected = true
                    });
                }
            }
            else if (!string.IsNullOrWhiteSpace(parsed.MediaUrl))
            {
                directUrls.Add(parsed.MediaUrl);
            }

            var meta = new MediaMetadata
            {
                Url = url,
                Platform = PlatformType.TikTok,
                Title = parsed.Title,
                Author = author,
                ThumbnailUrl = parsed.ThumbnailUrl,
                ContentType = isVideo ? "Video" : (isCarousel ? "Carousel" : "Foto"),
                IsCarousel = isCarousel,
                CarouselItems = carouselItems,
                DirectDownloadUrls = directUrls,
                SelectedFormat = isVideo ? "Video" : "Foto",
                SelectedQuality = isVideo ? "HD MP4" : "Original Quality",
                WithoutWatermark = true,
                AudioUrl = string.IsNullOrWhiteSpace(audioUrl) ? null : audioUrl
            };

            if (isVideo)
            {
                meta.AvailableOptions.Add(new MediaOption { Id = "1080p", Label = "HD MP4", Resolution = "1080p" });
                meta.AvailableOptions.Add(new MediaOption { Id = "720p", Label = "Standard (720p)", Resolution = "720p" });
            }
            else
            {
                meta.AvailableOptions.Add(new MediaOption { Id = "best", Label = "Original Quality", Resolution = "Original" });
                meta.AvailableOptions.Add(new MediaOption { Id = "medium", Label = "Standard", Resolution = "Medium" });
            }

            if (!string.IsNullOrWhiteSpace(meta.AudioUrl))
            {
                meta.AvailableOptions.Add(new MediaOption
                {
                    Id = "audio",
                    Label = "Audio Only (MP3)",
                    Extension = "mp3",
                    IsAudioOnly = true
                });
            }

            return meta;
        }
        catch
        {
            return null;
        }
    }

    private static ProfileMediaItem? ParseWarmItemElement(JsonElement el)
    {
        var id = el.TryGetProperty("id", out var idProp) ? idProp.GetString() ?? "" : "";
        if (string.IsNullOrWhiteSpace(id)) return null;

        var catStr = el.TryGetProperty("category", out var cProp) ? cProp.GetString() ?? "Reels" : "Reels";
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

        var carouselUrls = new List<string>();
        if (el.TryGetProperty("carousel_urls", out var cuProp) && cuProp.ValueKind == JsonValueKind.Array)
        {
            foreach (var u in cuProp.EnumerateArray())
            {
                var s = u.GetString();
                if (!string.IsNullOrWhiteSpace(s)) carouselUrls.Add(s);
            }
        }

        var isVideo = el.TryGetProperty("is_video", out var vProp) && vProp.GetBoolean();
        var isCarousel = el.TryGetProperty("is_carousel", out var icProp) && icProp.GetBoolean();
        var count = el.TryGetProperty("carousel_count", out var ccProp) && ccProp.TryGetInt32(out var ccVal)
            ? Math.Max(1, ccVal)
            : Math.Max(1, carouselUrls.Count);

        return new ProfileMediaItem
        {
            Id = id,
            Shortcode = el.TryGetProperty("shortcode", out var scProp) ? scProp.GetString() ?? id : id,
            Title = el.TryGetProperty("title", out var tProp) ? tProp.GetString() ?? "" : "",
            ThumbnailUrl = el.TryGetProperty("thumbnail_url", out var thProp) ? thProp.GetString() ?? "" : "",
            MediaUrl = el.TryGetProperty("media_url", out var mProp) ? mProp.GetString() ?? "" : "",
            Category = category,
            IsVideo = isVideo,
            IsCarousel = isCarousel,
            CarouselCount = count,
            CarouselUrls = carouselUrls,
            CreatedAt = dt,
            IsSelected = false
        };
    }
}
