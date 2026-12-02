using System.IO;
using System.Net.Http;
using System.Text.Json;
using AngleSharp;
using AngleSharp.Dom;
using Jint;
using Jint.Native;
using NesiaDownloader.Models;

namespace NesiaDownloader.Services;

public interface IJsEngineService
{
    Task<InstagramProfileMetadata?> ExtractInstagramProfileAsync(
        string urlOrUsername, 
        string? sessionId = null, 
        int maxPosts = 100, 
        CancellationToken ct = default);

    Task<MediaMetadata?> ExtractInstagramPostAsync(
        string url, 
        string? sessionId = null, 
        CancellationToken ct = default);

    Task<(List<ProfileMediaItem> Items, string? NextCursor, bool HasMore)> LoadMoreInstagramProfileAsync(
        string urlOrUsername,
        string? userId,
        string nextCursor,
        string? sessionId = null,
        int count = 33,
        CancellationToken ct = default);
}

public class JsResponse
{
    public string body { get; set; } = "";
    public int status { get; set; }
    public Dictionary<string, string> headers { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string text() => body;
}

public class JsElement(IElement element, string baseUri)
{
    public string text() => element.TextContent?.Trim() ?? "";
    public string attr(string name) => element.GetAttribute(name) ?? "";
    public string outerHtml() => element.OuterHtml;
    public string innerHtml() => element.InnerHtml;

    public JsElement? querySelector(string selector)
    {
        var el = element.QuerySelector(selector);
        return el != null ? new JsElement(el, baseUri) : null;
    }

    public JsElement[] querySelectorAll(string selector)
    {
        return element.QuerySelectorAll(selector).Select(el => new JsElement(el, baseUri)).ToArray();
    }
}

public class JsDocument(IDocument document, string baseUri)
{
    public JsElement? querySelector(string selector)
    {
        var el = document.QuerySelector(selector);
        return el != null ? new JsElement(el, baseUri) : null;
    }

    public JsElement[] querySelectorAll(string selector)
    {
        return document.QuerySelectorAll(selector).Select(el => new JsElement(el, baseUri)).ToArray();
    }
}

public static class JsHtmlParser
{
    private static readonly IBrowsingContext Context = BrowsingContext.New(Configuration.Default);

    public static JsDocument Parse(string html, string baseUri)
    {
        var parser = Context.GetService<AngleSharp.Html.Parser.IHtmlParser>() ?? new AngleSharp.Html.Parser.HtmlParser();
        var doc = parser.ParseDocument(html ?? "");
        return new JsDocument(doc, baseUri ?? "");
    }
}

public sealed class JsEngineService : IJsEngineService
{
    private readonly HttpClient _httpClient;
    private readonly System.Net.CookieContainer _cookieContainer;
    private readonly string _scriptPath;

    public JsEngineService()
    {
        _cookieContainer = new System.Net.CookieContainer();
        var handler = new SocketsHttpHandler
        {
            CookieContainer = _cookieContainer,
            UseCookies = false, // Dikontrol eksplisit via request.Headers agar request crawler publik bebas dari kontaminasi cookie sesi
            AutomaticDecompression = System.Net.DecompressionMethods.All,
            SslOptions = new System.Net.Security.SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = (_, _, _, _) => true
            },
            ConnectCallback = async (context, cancellationToken) =>
            {
                var entry = await System.Net.Dns.GetHostEntryAsync(context.DnsEndPoint.Host, System.Net.Sockets.AddressFamily.InterNetwork, cancellationToken);
                var ip = entry.AddressList.FirstOrDefault() ?? throw new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.HostNotFound);
                var socket = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);
                socket.NoDelay = true;
                try
                {
                    await socket.ConnectAsync(ip, context.DnsEndPoint.Port, cancellationToken);
                    return new System.Net.Sockets.NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }
        };

        _httpClient = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(25)
        };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36");

        var projectRootScript = Path.Combine(Directory.GetCurrentDirectory(), "tools", "instagram_extractor.js");
        if (File.Exists(projectRootScript))
        {
            _scriptPath = projectRootScript;
        }
        else
        {
            var baseDir = AppDomain.CurrentDomain.BaseDirectory;
            _scriptPath = Path.Combine(baseDir, "tools", "instagram_extractor.js");
        }
    }

    private JsResponse FetchUrl(string url, JsValue? options)
    {
        try
        {
            var isInstagram = url.Contains("instagram.com", StringComparison.OrdinalIgnoreCase);

            if (isInstagram && MetaAccountShield.IsUnderCoolDown())
            {
                var remaining = MetaAccountShield.GetRemainingCoolDownMinutes();
                Console.WriteLine($"[JsEngine] Request ke Instagram dibatalkan karena MetaAccountShield sedang aktif ({remaining} menit lagi).");
                return new JsResponse 
                { 
                    body = $"{{\"error\":\"Proteksi Akun Meta Aktif. Akun diistirahatkan demi keamanan ({remaining} menit lagi).\"}}", 
                    status = 429 
                };
            }

            var method = HttpMethod.Get;
            var headers = new Dictionary<string, string>();
            string? body = null;

            if (options != null && options.IsObject())
            {
                var opts = options.AsObject();
                var mVal = opts.Get("method");
                if (mVal.IsString())
                {
                    var mStr = mVal.AsString().ToUpperInvariant();
                    method = mStr switch
                    {
                        "POST" => HttpMethod.Post,
                        "HEAD" => HttpMethod.Head,
                        _ => HttpMethod.Get
                    };
                }

                var hVal = opts.Get("headers");
                if (hVal.IsObject())
                {
                    var hObj = hVal.AsObject();
                    foreach (var key in hObj.GetOwnPropertyKeys())
                    {
                        var keyStr = key.AsString();
                        headers[keyStr] = hObj.Get(keyStr).AsString();
                    }
                }

                var bVal = opts.Get("body");
                if (bVal.IsString())
                {
                    body = bVal.AsString();
                }
            }

            // Standarisasi header browser modern untuk Instagram
            if (isInstagram)
            {
                var ua = headers.TryGetValue("User-Agent", out var uVal) && !string.IsNullOrWhiteSpace(uVal)
                    ? uVal
                    : "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36";
                headers["User-Agent"] = ua;

                var isCrawler = ua.Contains("Googlebot", StringComparison.OrdinalIgnoreCase);
                var isHtmlNavigation = headers.TryGetValue("Accept", out var accVal) && accVal.Contains("text/html", StringComparison.OrdinalIgnoreCase);

                if (!isCrawler && !headers.ContainsKey("sec-ch-ua"))
                {
                    headers["sec-ch-ua"] = "\"Chromium\";v=\"124\", \"Google Chrome\";v=\"124\", \"Not-A.Brand\";v=\"99\"";
                    headers["sec-ch-ua-mobile"] = "?0";
                    headers["sec-ch-ua-platform"] = "\"Windows\"";
                }

                if (isHtmlNavigation)
                {
                    if (!isCrawler)
                    {
                        headers.TryAdd("Sec-Fetch-Dest", "document");
                        headers.TryAdd("Sec-Fetch-Mode", "navigate");
                        headers.TryAdd("Sec-Fetch-Site", "none");
                        headers.TryAdd("Upgrade-Insecure-Requests", "1");
                    }
                }
                else if (!isCrawler)
                {
                    if (!headers.ContainsKey("x-ig-app-id"))
                    {
                        headers["x-ig-app-id"] = "936619743392459";
                    }
                    if (!headers.ContainsKey("x-asbd-id"))
                    {
                        headers["x-asbd-id"] = "129477";
                    }
                    headers.TryAdd("Sec-Fetch-Dest", "empty");
                    headers.TryAdd("Sec-Fetch-Mode", "cors");
                    headers.TryAdd("Sec-Fetch-Site", "same-origin");
                    if (method == HttpMethod.Post)
                    {
                        headers.TryAdd("Origin", "https://www.instagram.com");
                    }
                }
            }

            using var request = new HttpRequestMessage(method, url);
            string contentType = "application/json";

            foreach (var kvp in headers)
            {
                if (kvp.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
                {
                    contentType = kvp.Value;
                }
                else
                {
                    request.Headers.TryAddWithoutValidation(kvp.Key, kvp.Value);
                }
            }

            if (!string.IsNullOrEmpty(body))
            {
                var mediaType = contentType.Split(';')[0].Trim();
                request.Content = new StringContent(body, System.Text.Encoding.UTF8, mediaType);
            }

            using var response = _httpClient.Send(request);
            var responseBytes = response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
            var content = System.Text.Encoding.UTF8.GetString(responseBytes);

            var finalUri = response.RequestMessage?.RequestUri?.ToString() ?? url;
            var respHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["X-Final-Url"] = finalUri
            };
            foreach (var h in response.Headers)
            {
                respHeaders[h.Key] = string.Join(", ", h.Value);
            }
            foreach (var h in response.Content.Headers)
            {
                respHeaders[h.Key] = string.Join(", ", h.Value);
            }

            int statusCode = (int)response.StatusCode;
            if (isInstagram &&
                (finalUri.Contains("/accounts/suspended", StringComparison.OrdinalIgnoreCase) ||
                 finalUri.Contains("/challenge/", StringComparison.OrdinalIgnoreCase) ||
                 (finalUri.Contains("/accounts/login", StringComparison.OrdinalIgnoreCase) && !url.Contains("/accounts/login", StringComparison.OrdinalIgnoreCase))))
            {
                Console.WriteLine($"[JsEngine] Instagram redirected {url} -> {finalUri} (Sesi akun butuh verifikasi / login ulang).");
                respHeaders["X-IG-Session-Invalid"] = "true";
                statusCode = 401;
            }

            // Inspeksi tanda-tanda pembatasan dari Meta
            if (isInstagram && statusCode != 401)
            {
                try
                {
                    MetaAccountShield.InspectResponse(statusCode, content, url);
                }
                catch (Exception shieldEx)
                {
                    Console.WriteLine($"[JsEngine] {shieldEx.Message}");
                }
            }

            return new JsResponse
            {
                body = content,
                status = statusCode,
                headers = respHeaders
            };
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[JsEngine] fetch error for {url}: {ex.Message}");
            return new JsResponse { body = ex.Message, status = 500 };
        }
    }

    private Engine CreateEngine()
    {
        var engine = new Engine(cfg =>
        {
            cfg.TimeoutInterval(TimeSpan.FromSeconds(45));
            cfg.MaxStatements(1_500_000);
        });

        engine.SetValue("fetch", new Func<string, JsValue, JsResponse>(FetchUrl));
        engine.SetValue("Html", new
        {
            parse = new Func<string, string, JsDocument>(JsHtmlParser.Parse)
        });
        engine.SetValue("getCookie", new Func<string, string, string>((domain, name) =>
        {
            try
            {
                var uri = new Uri(domain.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? domain : "https://" + domain);
                var cookies = _cookieContainer.GetCookies(uri);
                return cookies[name]?.Value ?? "";
            }
            catch
            {
                return "";
            }
        }));
        engine.SetValue("log", new Action<object>(msg =>
        {
            Console.WriteLine($"[JsEngine.Log] {msg}");
        }));

        return engine;
    }

    public async Task<InstagramProfileMetadata?> ExtractInstagramProfileAsync(
        string urlOrUsername, 
        string? sessionId = null, 
        int maxPosts = 100, 
        CancellationToken ct = default)
    {
        if (MetaAccountShield.IsUnderCoolDown())
        {
            var remaining = MetaAccountShield.GetRemainingCoolDownMinutes();
            throw new InvalidOperationException($"[Proteksi Akun Meta] Akun sedang diistirahatkan otomatis ({remaining} menit lagi) demi keamanan agar tidak diblokir Instagram. Alasan: {MetaAccountShield.GetLastCoolDownReason()}");
        }

        InstagramProfileMetadata? inBrowserMeta = null;
        bool hasWebViewSession = (!string.IsNullOrWhiteSpace(sessionId) || InstagramAuthService.HasActiveWebViewSession())
                                 && Directory.Exists(InstagramAuthService.WebViewProfileDirectory);

        // 1. JALUR UTAMA SAAT LOGIN: 100% In-Browser JavaScript di dalam WebView2 (Aman dari deteksi TLS Meta & mendukung Story/Highlight penuh)
        if (hasWebViewSession)
        {
            try
            {
                var inBrowserJson = await InstagramAuthService.ExtractProfileInBrowserJsAsync(urlOrUsername, maxPosts, ct);
                if (!string.IsNullOrWhiteSpace(inBrowserJson))
                {
                    inBrowserMeta = ParseProfileMetadataFromJson(inBrowserJson, throwOnSecurityError: true);
                    if (inBrowserMeta != null)
                    {
                        var browserFeedCount = inBrowserMeta.Items.Count(i => i.Category is ProfileMediaCategory.Foto or ProfileMediaCategory.Reels);
                        var browserStoryHlCount = inBrowserMeta.Items.Count(i => i.Category is ProfileMediaCategory.Story or ProfileMediaCategory.Highlight);
                        Console.WriteLine($"[JsEngine.InBrowser] Extracted {inBrowserMeta.Username}: Feed={browserFeedCount}, Story/Highlight={browserStoryHlCount}");

                        if (browserFeedCount > 0 || inBrowserMeta.IsPrivate)
                        {
                            return inBrowserMeta;
                        }
                    }
                }
            }
            catch (InvalidOperationException)
            {
                throw;
            }
            catch (Exception wbEx)
            {
                Console.WriteLine($"[JsEngine.InBrowser] Notice: {wbEx.Message}");
            }
        }

        // 2. JALUR PUBLIK ANONIM (Atau pelengkap Feed publik tanpa membocorkan cookie sesi WebView2 ke .NET HttpClient)
        var anonMeta = await Task.Run(() =>
        {
            if (!File.Exists(_scriptPath))
            {
                throw new FileNotFoundException($"Skrip JavaScript extractor tidak ditemukan di: {_scriptPath}");
            }

            var scriptContent = File.ReadAllText(_scriptPath);
            Console.WriteLine($"[JsEngine] Executing script at: {_scriptPath} (Length: {new FileInfo(_scriptPath).Length})");
            var engine = CreateEngine();
            engine.Execute(scriptContent);

            // PENTING: Jangan pernah mengirim cookie WebView2 melalui .NET SocketsHttpHandler agar akun aman dari peringatan Meta
            var effectiveSession = hasWebViewSession || MetaAccountShield.IsUnderCoolDown()
                ? string.Empty
                : (sessionId ?? string.Empty);

            var jsCall = $"InstagramExtractor.extract({JsonSerializer.Serialize(urlOrUsername)}, {JsonSerializer.Serialize(effectiveSession)}, {maxPosts})";
            var resultValue = engine.Evaluate(jsCall);
            var jsonResult = resultValue.AsString();
            if (string.IsNullOrWhiteSpace(jsonResult))
            {
                throw new InvalidOperationException("Hasil ekstraksi JavaScript kosong.");
            }

            return ParseProfileMetadataFromJson(jsonResult, throwOnSecurityError: true)
                   ?? throw new InvalidOperationException("Gagal mengekstrak profil Instagram.");
        }, ct);

        if (inBrowserMeta != null && anonMeta != null)
        {
            // Gabungkan feed publik ke hasil In-Browser (yang sudah memiliki Story & Highlight serta has_session = true)
            if (string.IsNullOrEmpty(inBrowserMeta.ProfilePicUrl)) inBrowserMeta.ProfilePicUrl = anonMeta.ProfilePicUrl;
            if (string.IsNullOrEmpty(inBrowserMeta.Biography)) inBrowserMeta.Biography = anonMeta.Biography;
            if (inBrowserMeta.FollowersCount == 0) inBrowserMeta.FollowersCount = anonMeta.FollowersCount;
            if (inBrowserMeta.FollowingCount == 0) inBrowserMeta.FollowingCount = anonMeta.FollowingCount;
            if (inBrowserMeta.PostsCount == 0) inBrowserMeta.PostsCount = anonMeta.PostsCount;

            var anonFeed = anonMeta.Items.Where(i => i.Category is ProfileMediaCategory.Foto or ProfileMediaCategory.Reels).ToList();
            if (anonFeed.Count > 0)
            {
                inBrowserMeta.Items.InsertRange(0, anonFeed);
            }
            return inBrowserMeta;
        }

        return inBrowserMeta ?? anonMeta;
    }

    public async Task<(List<ProfileMediaItem> Items, string? NextCursor, bool HasMore)> LoadMoreInstagramProfileAsync(
        string urlOrUsername,
        string? userId,
        string nextCursor,
        string? sessionId = null,
        int count = 33,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(nextCursor))
        {
            return ([], null, false);
        }

        if (MetaAccountShield.IsUnderCoolDown())
        {
            return ([], null, false);
        }

        bool hasWebViewSession = (!string.IsNullOrWhiteSpace(sessionId) || InstagramAuthService.HasActiveWebViewSession())
                                 && Directory.Exists(InstagramAuthService.WebViewProfileDirectory);

        if (hasWebViewSession)
        {
            var json = await InstagramAuthService.LoadMoreProfileFeedInBrowserAsync(urlOrUsername, userId, nextCursor, count, ct);
            if (!string.IsNullOrWhiteSpace(json))
            {
                var parsed = ParseProfileMetadataFromJson(json, throwOnSecurityError: false);
                if (parsed != null)
                {
                    return (parsed.Items, parsed.NextCursor, parsed.HasMore);
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(sessionId) && !hasWebViewSession)
        {
            return await Task.Run<(List<ProfileMediaItem>, string?, bool)>(() =>
            {
                if (!File.Exists(_scriptPath)) return ([], null, false);
                var engine = CreateEngine();
                engine.Execute(File.ReadAllText(_scriptPath));
                var jsCall = $"InstagramExtractor.loadMoreProfile({JsonSerializer.Serialize(urlOrUsername)}, {JsonSerializer.Serialize(userId ?? "")}, {JsonSerializer.Serialize(nextCursor)}, {JsonSerializer.Serialize(sessionId)}, {count})";
                var raw = engine.Evaluate(jsCall).AsString();
                if (string.IsNullOrWhiteSpace(raw)) return ([], null, false);
                var parsed = ParseProfileMetadataFromJson(raw, throwOnSecurityError: false);
                return parsed != null ? (parsed.Items, parsed.NextCursor, parsed.HasMore) : ([], null, false);
            }, ct);
        }

        return ([], null, false);
    }

    private static readonly System.Text.RegularExpressions.Regex LoneSurrogateEscapeRegex = new(
        @"\\u[dD][89aAbB][0-9a-fA-F]{2}(?!\\u[dD][c-fC-F][0-9a-fA-F]{2})|(?<!\\u[dD][89aAbB][0-9a-fA-F]{2})\\u[dD][c-fC-F][0-9a-fA-F]{2}",
        System.Text.RegularExpressions.RegexOptions.Compiled);

    private static string SanitizeJsonSurrogates(string json)
    {
        if (string.IsNullOrEmpty(json)) return json;
        var cleaned = LoneSurrogateEscapeRegex.Replace(json, "");
        var sb = new System.Text.StringBuilder(cleaned.Length);
        for (int i = 0; i < cleaned.Length; i++)
        {
            char c = cleaned[i];
            if (char.IsHighSurrogate(c))
            {
                if (i + 1 < cleaned.Length && char.IsLowSurrogate(cleaned[i + 1]))
                {
                    sb.Append(c);
                    sb.Append(cleaned[++i]);
                }
            }
            else if (!char.IsLowSurrogate(c))
            {
                sb.Append(c);
            }
        }
        return sb.ToString();
    }

    public static InstagramProfileMetadata? ParseProfileMetadataFromJson(string jsonResult, bool throwOnSecurityError = false)
    {
        jsonResult = SanitizeJsonSurrogates(jsonResult);
        using var doc = JsonDocument.Parse(jsonResult);
        var root = doc.RootElement;

        if (root.TryGetProperty("debug_logs", out var dlElem) && dlElem.ValueKind == JsonValueKind.Array)
        {
            foreach (var d in dlElem.EnumerateArray())
            {
                Console.WriteLine($"[InBrowserJS.Debug] {d.GetString()}");
            }
        }

        if (!root.TryGetProperty("success", out var sProp) || !sProp.GetBoolean())
        {
            var errMsg = root.TryGetProperty("error", out var eProp) ? eProp.GetString() ?? "" : "Gagal mengekstrak profil Instagram.";
            if (throwOnSecurityError)
            {
                throw new InvalidOperationException(errMsg);
            }
            return null;
        }

        var profileMeta = new InstagramProfileMetadata();
        if (root.TryGetProperty("profile", out var pElem))
        {
            profileMeta.Username = pElem.TryGetProperty("username", out var u) ? u.GetString() ?? "" : "";
            profileMeta.UserId = pElem.TryGetProperty("user_id", out var uid) ? uid.GetString() ?? "" : "";
            profileMeta.FullName = pElem.TryGetProperty("full_name", out var fn) ? fn.GetString() ?? "" : "";
            profileMeta.Biography = pElem.TryGetProperty("biography", out var bio) ? bio.GetString() ?? "" : "";
            profileMeta.ProfilePicUrl = pElem.TryGetProperty("profile_pic_url", out var pp) ? pp.GetString() ?? "" : "";
            profileMeta.FollowersCount = pElem.TryGetProperty("followers_count", out var fc) ? fc.GetInt32() : 0;
            profileMeta.FollowingCount = pElem.TryGetProperty("following_count", out var fgc) ? fgc.GetInt32() : 0;
            profileMeta.PostsCount = pElem.TryGetProperty("posts_count", out var pc) ? pc.GetInt32() : 0;
            profileMeta.IsPrivate = pElem.TryGetProperty("is_private", out var ip) && ip.GetBoolean();
            profileMeta.HasStoriesOrHighlightsAccess = pElem.TryGetProperty("has_session", out var hs) && hs.GetBoolean();
            profileMeta.NextCursor = pElem.TryGetProperty("next_cursor", out var nc) ? nc.GetString() : null;
            profileMeta.HasMore = pElem.TryGetProperty("has_more", out var hm) && hm.GetBoolean();
            if (pElem.TryGetProperty("pending_highlight_ids", out var phi) && phi.ValueKind == JsonValueKind.Array)
            {
                foreach (var hId in phi.EnumerateArray())
                {
                    var s = hId.GetString();
                    if (!string.IsNullOrWhiteSpace(s)) profileMeta.PendingHighlightIds.Add(s);
                }
            }
            if (pElem.TryGetProperty("highlight_titles", out var ht) && ht.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in ht.EnumerateObject())
                {
                    var val = prop.Value.GetString();
                    if (!string.IsNullOrWhiteSpace(val)) profileMeta.HighlightTitles[prop.Name] = val;
                }
            }
        }
        if (string.IsNullOrWhiteSpace(profileMeta.NextCursor) && root.TryGetProperty("next_cursor", out var rnc))
        {
            profileMeta.NextCursor = rnc.GetString();
        }
        if (!profileMeta.HasMore && root.TryGetProperty("has_more", out var rhm))
        {
            profileMeta.HasMore = rhm.GetBoolean();
        }

        JsonElement itemsElem = default;
        bool hasItems = false;
        if (pElem.ValueKind == JsonValueKind.Object && pElem.TryGetProperty("items", out itemsElem) && itemsElem.ValueKind == JsonValueKind.Array)
        {
            hasItems = true;
        }
        else if (root.TryGetProperty("items", out itemsElem) && itemsElem.ValueKind == JsonValueKind.Array)
        {
            hasItems = true;
        }

        if (hasItems)
        {
            foreach (var el in itemsElem.EnumerateArray())
            {
                var catStr = el.TryGetProperty("category", out var cp) ? cp.GetString() ?? "Foto" : "Foto";
                var category = catStr switch
                {
                    "Reels" => ProfileMediaCategory.Reels,
                    "Story" => ProfileMediaCategory.Story,
                    "Highlight" => ProfileMediaCategory.Highlight,
                    _ => ProfileMediaCategory.Foto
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

                profileMeta.Items.Add(new ProfileMediaItem
                {
                    Id = el.TryGetProperty("id", out var idp) ? idp.GetString() ?? "" : "",
                    Shortcode = el.TryGetProperty("shortcode", out var scp) ? scp.GetString() ?? "" : "",
                    Title = el.TryGetProperty("title", out var tp) ? DecodeHtmlAndUnicodeEntities(tp.GetString() ?? "") : "",
                    ThumbnailUrl = el.TryGetProperty("thumbnail_url", out var thp) ? thp.GetString() ?? "" : "",
                    MediaUrl = el.TryGetProperty("media_url", out var mp) ? mp.GetString() ?? "" : "",
                    Category = category,
                    IsVideo = el.TryGetProperty("is_video", out var ivp) && ivp.GetBoolean(),
                    IsCarousel = isCarousel,
                    CarouselCount = carouselCount,
                    CarouselUrls = carouselUrls,
                    IsSelected = false,
                    CreatedAt = dt,
                    AlbumTitle = el.TryGetProperty("album_title", out var atp) && atp.GetString() is { } atStr ? DecodeHtmlAndUnicodeEntities(atStr) : null,
                    AlbumId = el.TryGetProperty("album_id", out var aip) ? aip.GetString() : null
                });
            }
        }

        return profileMeta;
    }

    private static void ParseAndAddFeedItems(InstagramProfileMetadata profileMeta, string rawFeed)
    {
        try
        {
            var cleanJson = rawFeed.Trim();
            if (cleanJson.StartsWith("for (;;);")) cleanJson = cleanJson[9..].Trim();
            if (cleanJson.StartsWith('"') && cleanJson.EndsWith('"'))
            {
                cleanJson = System.Text.RegularExpressions.Regex.Unescape(cleanJson[1..^1]);
            }

            using var doc = JsonDocument.Parse(cleanJson);
            var root = doc.RootElement;

            JsonElement edgesElem = default;
            bool foundEdges = false;

            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out var dataElem))
            {
                if (dataElem.ValueKind == JsonValueKind.Object &&
                    dataElem.TryGetProperty("xdt_api__v1__feed__user_timeline_graphql_connection", out var connElem) &&
                    connElem.ValueKind == JsonValueKind.Object &&
                    connElem.TryGetProperty("edges", out edgesElem) && edgesElem.ValueKind == JsonValueKind.Array)
                {
                    foundEdges = true;
                }
                else if (dataElem.ValueKind == JsonValueKind.Object &&
                         dataElem.TryGetProperty("user", out var userElem) &&
                         userElem.ValueKind == JsonValueKind.Object &&
                         userElem.TryGetProperty("edge_owner_to_timeline_media", out var tmElem) &&
                         tmElem.ValueKind == JsonValueKind.Object &&
                         tmElem.TryGetProperty("edges", out edgesElem) && edgesElem.ValueKind == JsonValueKind.Array)
                {
                    foundEdges = true;
                }
            }

            var seenIds = new HashSet<string>(profileMeta.Items.Select(i => i.Id), StringComparer.OrdinalIgnoreCase);

            if (foundEdges)
            {
                int itemIdx = 0;
                foreach (var edge in edgesElem.EnumerateArray())
                {
                    if (!edge.TryGetProperty("node", out var node)) continue;
                    itemIdx++;

                    if (node.TryGetProperty("user", out var uObj) && uObj.ValueKind == JsonValueKind.Object)
                    {
                        if (string.IsNullOrEmpty(profileMeta.ProfilePicUrl))
                        {
                            if (uObj.TryGetProperty("hd_profile_pic_url_info", out var hdPic) && hdPic.ValueKind == JsonValueKind.Object && hdPic.TryGetProperty("url", out var hdUrl))
                            {
                                profileMeta.ProfilePicUrl = hdUrl.GetString() ?? "";
                            }
                            else if (uObj.TryGetProperty("profile_pic_url", out var pUrl))
                            {
                                profileMeta.ProfilePicUrl = pUrl.GetString() ?? "";
                            }
                        }
                        if (uObj.TryGetProperty("full_name", out var fnProp))
                        {
                            var fnStr = fnProp.GetString();
                            if (!string.IsNullOrWhiteSpace(fnStr))
                            {
                                profileMeta.FullName = fnStr;
                            }
                        }
                    }

                    var pk = node.TryGetProperty("pk", out var pkProp) ? pkProp.GetString() : null;
                    if (string.IsNullOrEmpty(pk) && node.TryGetProperty("id", out var idProp)) pk = idProp.GetString();
                    pk ??= $"post_{itemIdx}";

                    var code = node.TryGetProperty("code", out var cProp) ? cProp.GetString() : null;
                    if (string.IsNullOrEmpty(code) && node.TryGetProperty("shortcode", out var scProp)) code = scProp.GetString();
                    code ??= pk;

                    if (seenIds.Contains(pk) || seenIds.Contains(code)) continue;

                    var cap = "";
                    if (node.TryGetProperty("caption", out var capProp) && capProp.ValueKind == JsonValueKind.Object &&
                        capProp.TryGetProperty("text", out var textProp))
                    {
                        cap = textProp.GetString() ?? "";
                    }

                    var title = !string.IsNullOrWhiteSpace(cap)
                        ? (cap.Contains('\n') ? cap.Split('\n')[0] : cap)
                        : $"Post {itemIdx}";
                    if (title.Length > 80) title = title[..80];

                    var isVid = false;
                    if (node.TryGetProperty("is_video", out var ivProp)) isVid = ivProp.GetBoolean();
                    if (!isVid && node.TryGetProperty("media_type", out var mtProp)) isVid = mtProp.GetInt32() == 2;
                    if (!isVid && node.TryGetProperty("product_type", out var ptProp)) isVid = ptProp.GetString() == "clips";

                    var thumb = "";
                    if (node.TryGetProperty("image_versions2", out var iv2Prop) &&
                        iv2Prop.TryGetProperty("candidates", out var candsProp) &&
                        candsProp.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var cand in candsProp.EnumerateArray())
                        {
                            if (cand.TryGetProperty("url", out var uProp))
                            {
                                thumb = uProp.GetString() ?? "";
                                break;
                            }
                        }
                    }
                    if (string.IsNullOrEmpty(thumb) && node.TryGetProperty("display_url", out var duProp))
                    {
                        thumb = duProp.GetString() ?? "";
                    }

                    var carouselUrls = new List<string>();
                    var isCarousel = false;

                    if (node.TryGetProperty("carousel_media", out var cmProp) && cmProp.ValueKind == JsonValueKind.Array)
                    {
                        isCarousel = true;
                        foreach (var slide in cmProp.EnumerateArray())
                        {
                            if (slide.TryGetProperty("image_versions2", out var sIv2) &&
                                sIv2.TryGetProperty("candidates", out var sCands) &&
                                sCands.ValueKind == JsonValueKind.Array)
                            {
                                foreach (var c in sCands.EnumerateArray())
                                {
                                    if (c.TryGetProperty("url", out var cu))
                                    {
                                        carouselUrls.Add(cu.GetString() ?? "");
                                        break;
                                    }
                                }
                            }
                        }
                    }

                    if (carouselUrls.Count == 0 && !string.IsNullOrEmpty(thumb))
                    {
                        carouselUrls.Add(thumb);
                    }

                    var mediaUrl = thumb;
                    if (isVid && node.TryGetProperty("video_versions", out var vvProp) && vvProp.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var v in vvProp.EnumerateArray())
                        {
                            if (v.TryGetProperty("url", out var vu))
                            {
                                mediaUrl = vu.GetString() ?? thumb;
                                break;
                            }
                        }
                    }

                    DateTime? dt = null;
                    if (node.TryGetProperty("taken_at", out var taProp) && taProp.TryGetInt64(out var ts))
                    {
                        dt = DateTimeOffset.FromUnixTimeSeconds(ts).UtcDateTime;
                    }
                    else if (node.TryGetProperty("created_at", out var caProp) && caProp.TryGetInt64(out var ts2))
                    {
                        dt = DateTimeOffset.FromUnixTimeSeconds(ts2).UtcDateTime;
                    }

                    seenIds.Add(pk);
                    seenIds.Add(code);

                    profileMeta.Items.Insert(itemIdx - 1, new ProfileMediaItem
                    {
                        Id = pk,
                        Shortcode = code,
                        Title = title,
                        ThumbnailUrl = thumb,
                        MediaUrl = mediaUrl,
                        Category = isVid ? ProfileMediaCategory.Reels : ProfileMediaCategory.Foto,
                        IsVideo = isVid,
                        IsCarousel = isCarousel,
                        CarouselCount = carouselUrls.Count,
                        CarouselUrls = carouselUrls,
                        IsSelected = false,
                        CreatedAt = dt
                    });
                }
            }
            else if (root.ValueKind == JsonValueKind.Array)
            {
                int itemIdx = 0;
                foreach (var el in root.EnumerateArray())
                {
                    itemIdx++;
                    var href = el.TryGetProperty("href", out var hProp) ? hProp.GetString() ?? "" : "";
                    var img = el.TryGetProperty("img", out var iProp) ? iProp.GetString() ?? "" : "";
                    var alt = el.TryGetProperty("alt", out var aProp) ? aProp.GetString() ?? "" : "";

                    var code = "";
                    var m = System.Text.RegularExpressions.Regex.Match(href, @"/(?:p|reel|reels)/([^/?#]+)");
                    if (m.Success) code = m.Groups[1].Value;
                    if (string.IsNullOrEmpty(code)) code = $"post_{itemIdx}";

                    if (seenIds.Contains(code)) continue;

                    var isVid = href.Contains("/reel/") || href.Contains("/reels/");
                    var title = !string.IsNullOrWhiteSpace(alt)
                        ? (alt.Contains('\n') ? alt.Split('\n')[0] : alt)
                        : $"Post {itemIdx}";
                    if (title.Length > 80) title = title[..80];

                    if (string.IsNullOrWhiteSpace(img))
                    {
                        img = $"https://www.instagram.com/p/{code}/media/?size=l";
                    }

                    seenIds.Add(code);
                    profileMeta.Items.Insert(itemIdx - 1, new ProfileMediaItem
                    {
                        Id = code,
                        Shortcode = code,
                        Title = title,
                        ThumbnailUrl = img,
                        MediaUrl = img,
                        Category = isVid ? ProfileMediaCategory.Reels : ProfileMediaCategory.Foto,
                        IsVideo = isVid,
                        IsCarousel = false,
                        CarouselCount = 1,
                        CarouselUrls = [img],
                        IsSelected = false,
                        CreatedAt = null
                    });
                }
            }

            if (profileMeta.PostsCount == 0 && profileMeta.Items.Count > 0)
            {
                profileMeta.PostsCount = profileMeta.Items.Count(i => i.Category is ProfileMediaCategory.Foto or ProfileMediaCategory.Reels);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[JsEngine] ParseAndAddFeedItems ex: {ex.Message}");
        }
    }

    public async Task<MediaMetadata?> ExtractInstagramPostAsync(
        string url, 
        string? sessionId = null, 
        CancellationToken ct = default)
    {
        bool hasWebViewSession = (!string.IsNullOrWhiteSpace(sessionId) || InstagramAuthService.HasActiveWebViewSession())
                                 && Directory.Exists(InstagramAuthService.WebViewProfileDirectory);

        // Jika tautan adalah Story (/stories/<username>/<id>) dan sesi WebView2 aktif, ekstrak via In-Browser JS
        if (hasWebViewSession && url.Contains("/stories/", StringComparison.OrdinalIgnoreCase))
        {
            var mStory = System.Text.RegularExpressions.Regex.Match(url, @"instagram\.com/stories/([^/?#]+)(?:/(\d+))?", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (mStory.Success)
            {
                var storyUser = mStory.Groups[1].Value;
                var targetStoryId = mStory.Groups[2].Success ? mStory.Groups[2].Value : "";
                if (!storyUser.Equals("highlights", StringComparison.OrdinalIgnoreCase))
                {
                    var profMeta = await ExtractInstagramProfileAsync(storyUser, sessionId, 20, ct);
                    if (profMeta != null)
                    {
                        var stories = profMeta.Items.Where(i => i.Category == ProfileMediaCategory.Story).ToList();
                        if (!string.IsNullOrEmpty(targetStoryId))
                        {
                            var match = stories.FirstOrDefault(s => s.Id.Contains(targetStoryId) || s.Shortcode.Contains(targetStoryId));
                            if (match != null) stories = [match];
                        }
                        if (stories.Count > 0)
                        {
                            var first = stories[0];
                            var meta = new MediaMetadata
                            {
                                Url = url,
                                Platform = PlatformType.Instagram,
                                Title = $"Story {profMeta.Username}",
                                Author = profMeta.Username,
                                ThumbnailUrl = first.ThumbnailUrl,
                                ContentType = stories.Count > 1 ? "Carousel" : "Story",
                                IsCarousel = stories.Count > 1,
                                DirectDownloadUrls = stories.Select(s => s.MediaUrl).Where(u => !string.IsNullOrEmpty(u)).ToList(),
                                SelectedFormat = first.IsVideo ? "Video" : "Foto",
                                SelectedQuality = first.IsVideo ? "1080p (Terbaik)" : "Terbaik (Resolusi Asli)",
                                CarouselItems = stories.Select((s, idx) => new CarouselMediaItem
                                {
                                    Index = idx + 1,
                                    ThumbnailUrl = s.ThumbnailUrl,
                                    MediaUrl = s.MediaUrl,
                                    IsVideo = s.IsVideo,
                                    IsSelected = true
                                }).ToList()
                            };
                            meta.AvailableOptions.Add(new MediaOption { Id = "best", Label = "Terbaik (Resolusi Asli)", Resolution = "Original" });
                            return meta;
                        }
                    }
                }
            }
        }

        // 1. JALUR UTAMA: In-Browser WebView2 asli (Mendukung Carousel 8 slide 1080p penuh, bebas pemblokiran crawler)
        if (hasWebViewSession)
        {
            try
            {
                var inBrowserJson = await InstagramAuthService.ExtractPostInBrowserJsAsync(url, ct);
                if (!string.IsNullOrWhiteSpace(inBrowserJson))
                {
                    var meta = ParsePostMetadataFromJson(inBrowserJson, url);
                    if (meta != null && (!string.IsNullOrEmpty(meta.ThumbnailUrl) || meta.DirectDownloadUrls.Count > 0))
                    {
                        Console.WriteLine($"[JsEngine] Successfully extracted post via In-Browser WebView2: {meta.Title} ({meta.CarouselItems.Count} slides)");
                        return meta;
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[JsEngine] In-Browser post extraction notice: {ex.Message}");
            }
        }

        // 2. FALLBACK: Ekstraksi via JavaScript Engine (Jint)
        return await Task.Run(() =>
        {
            if (!File.Exists(_scriptPath))
            {
                throw new FileNotFoundException($"Skrip JavaScript extractor tidak ditemukan di: {_scriptPath}");
            }

            var scriptContent = File.ReadAllText(_scriptPath);
            var engine = CreateEngine();
            engine.Execute(scriptContent);

            // Jangan pernah mengirim cookie WebView2 melalui .NET SocketsHttpHandler
            var effectiveSession = hasWebViewSession || MetaAccountShield.IsUnderCoolDown()
                ? string.Empty
                : (sessionId ?? string.Empty);

            var jsCall = $"InstagramExtractor.extractPost({JsonSerializer.Serialize(url)}, {JsonSerializer.Serialize(effectiveSession)})";
            var resultValue = engine.Evaluate(jsCall);
            var jsonResult = resultValue.AsString();
            if (string.IsNullOrWhiteSpace(jsonResult)) return null;

            return ParsePostMetadataFromJson(jsonResult, url);
        }, ct);
    }

    public static string DecodeHtmlAndUnicodeEntities(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        try
        {
            // 1. Decode hex entities termasuk Unicode di atas 0xFFFF (misal &#x1d4f8; -> 𝓸)
            text = System.Text.RegularExpressions.Regex.Replace(text, @"&#x([0-9a-fA-F]+);", m =>
            {
                try
                {
                    int code = Convert.ToInt32(m.Groups[1].Value, 16);
                    return char.ConvertFromUtf32(code);
                }
                catch { return m.Value; }
            });

            // 2. Decode decimal entities (misal &#120056;)
            text = System.Text.RegularExpressions.Regex.Replace(text, @"&#([0-9]+);", m =>
            {
                try
                {
                    int code = Convert.ToInt32(m.Groups[1].Value, 10);
                    return char.ConvertFromUtf32(code);
                }
                catch { return m.Value; }
            });

            // 3. Decode standard named entities (&quot;, &amp;, &lt;, &gt;, etc.)
            text = System.Net.WebUtility.HtmlDecode(text);
        }
        catch { }
        return text.Trim();
    }

    public static MediaMetadata? ParsePostMetadataFromJson(string jsonResult, string url)
    {
        if (string.IsNullOrWhiteSpace(jsonResult)) return null;

        jsonResult = SanitizeJsonSurrogates(jsonResult);
        using var doc = JsonDocument.Parse(jsonResult);
        var root = doc.RootElement;
        if (!root.TryGetProperty("success", out var sProp) || !sProp.GetBoolean())
        {
            var errMsg = root.TryGetProperty("error", out var eProp) ? eProp.GetString() ?? "" : "";
            if (!string.IsNullOrEmpty(errMsg))
            {
                throw new InvalidOperationException(errMsg);
            }
            return null;
        }

        var rawTitle = root.TryGetProperty("title", out var tProp) ? tProp.GetString() ?? "Instagram Media" : "Instagram Media";
        var rawAuthor = root.TryGetProperty("author", out var aProp) ? aProp.GetString() ?? "" : "";
        var thumb = root.TryGetProperty("thumbnail_url", out var thProp) ? thProp.GetString() ?? "" : "";
        var isVideo = root.TryGetProperty("is_video", out var ivProp) && ivProp.ValueKind == JsonValueKind.True;
        var isCarousel = root.TryGetProperty("is_carousel", out var icProp) && icProp.ValueKind == JsonValueKind.True;
        var contentType = root.TryGetProperty("content_type", out var ctProp) 
            ? ctProp.GetString() ?? (isCarousel ? "Carousel" : (isVideo ? "Reel" : "Postingan")) 
            : (isCarousel ? "Carousel" : (isVideo ? "Reel" : "Postingan"));

        var title = DecodeHtmlAndUnicodeEntities(rawTitle);
        var author = DecodeHtmlAndUnicodeEntities(rawAuthor);

        var directUrls = new List<string>();
        if (root.TryGetProperty("download_urls", out var duProp) && duProp.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in duProp.EnumerateArray())
            {
                var u = item.GetString();
                if (!string.IsNullOrEmpty(u)) directUrls.Add(u);
            }
        }

        var carouselItems = new List<CarouselMediaItem>();
        if (root.TryGetProperty("carousel_items", out var ciProp) && ciProp.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in ciProp.EnumerateArray())
            {
                carouselItems.Add(new CarouselMediaItem
                {
                    Index = item.TryGetProperty("index", out var ix) ? ix.GetInt32() : carouselItems.Count + 1,
                    ThumbnailUrl = item.TryGetProperty("thumbnail_url", out var tu) ? tu.GetString() ?? "" : "",
                    MediaUrl = item.TryGetProperty("media_url", out var mu) ? mu.GetString() ?? "" : "",
                    IsVideo = item.TryGetProperty("is_video", out var civ) && civ.ValueKind == JsonValueKind.True,
                    IsSelected = true
                });
            }
        }

        // Tangani parameter semantik ?img_index=X jika ada pada URL
        int? imgIndex = null;
        var mIdx = System.Text.RegularExpressions.Regex.Match(url, @"[?&]img_index=(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (mIdx.Success && int.TryParse(mIdx.Groups[1].Value, out var idxVal) && idxVal > 0)
        {
            imgIndex = idxVal;
        }

        if (isCarousel && carouselItems.Count > 0)
        {
            if (imgIndex.HasValue && imgIndex.Value <= carouselItems.Count)
            {
                thumb = carouselItems[imgIndex.Value - 1].ThumbnailUrl;
            }
            else if (string.IsNullOrEmpty(thumb) || !string.IsNullOrEmpty(carouselItems[0].ThumbnailUrl))
            {
                thumb = carouselItems[0].ThumbnailUrl;
            }
        }
        else if (string.IsNullOrEmpty(thumb) && directUrls.Count > 0)
        {
            thumb = directUrls[0];
        }

        var metadata = new MediaMetadata
        {
            Url = url,
            Platform = PlatformType.Instagram,
            Title = title,
            Author = author,
            ThumbnailUrl = thumb,
            ContentType = contentType,
            IsCarousel = isCarousel,
            CarouselItems = carouselItems,
            DirectDownloadUrls = directUrls,
            SelectedFormat = isVideo ? "Video" : "Foto",
            SelectedQuality = isVideo ? "1080p (Terbaik)" : "Terbaik (Resolusi Asli)",
            RawJson = jsonResult
        };

        if (isVideo)
        {
            metadata.AvailableOptions.Add(new MediaOption { Id = "1080p", Label = "1080p (Terbaik)", Resolution = "1080p" });
            metadata.AvailableOptions.Add(new MediaOption { Id = "720p", Label = "720p (Sedang)", Resolution = "720p" });
        }
        else
        {
            metadata.AvailableOptions.Add(new MediaOption { Id = "best", Label = "Terbaik (Resolusi Asli)", Resolution = "Original" });
            metadata.AvailableOptions.Add(new MediaOption { Id = "medium", Label = "Sedang", Resolution = "Medium" });
            metadata.AvailableOptions.Add(new MediaOption { Id = "low", Label = "Hemat data", Resolution = "Low" });
        }

        return metadata;
    }
}
