using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using NesiaDownloader.Models;

namespace NesiaDownloader.Services;

public interface ITikTokAuthService
{
    Task<string?> LoginAndGetSessionAsync();
    Task LogoutAsync();
    Task ClearSessionAsync() => LogoutAsync();
    bool IsLoggedIn { get; }
    string? CurrentSessionId { get; }
    string? CookiesFilePath { get; }
    event Action<string>? OnSessionChanged;
}

public sealed class TikTokAuthService(IStorageService storageService) : ITikTokAuthService
{
    private static readonly SemaphoreSlim WebViewLock = new(1, 1);
    private static volatile bool _isInteractiveLoginActive;

    private static Dispatcher? _warmDispatcher;
    private static Window? _warmWindow;
    private static WebView2? _warmWebView;
    private static TaskCompletionSource<string?>? _warmPendingResult;
    private static volatile bool _warmReady;
    private static DateTime _warmLastUsedUtc = DateTime.MinValue;
    private static System.Threading.Timer? _warmIdleTimer;

    public static string WebViewProfileDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NesiaDownloader",
        "TikTokAuthWebView");

    public static string DefaultCookiesFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NesiaDownloader",
        "cookies_tiktok.txt");

    public event Action<string>? OnSessionChanged;

    public string? CurrentSessionId => storageService.GetSettings().TikTokSessionId;

    public bool IsLoggedIn => !string.IsNullOrWhiteSpace(CurrentSessionId) || HasActiveWebViewSession();

    public string? CookiesFilePath => File.Exists(DefaultCookiesFilePath) ? DefaultCookiesFilePath : null;

    public static bool HasActiveWebViewSession()
    {
        if (!Directory.Exists(WebViewProfileDirectory))
            return false;

        try
        {
            var cookieStr = GetCleanCookieString();
            if (!string.IsNullOrWhiteSpace(cookieStr) &&
                (cookieStr.Contains("sessionid=", StringComparison.OrdinalIgnoreCase) ||
                 cookieStr.Contains("sessionid_ss=", StringComparison.OrdinalIgnoreCase) ||
                 cookieStr.Contains("sid_tt=", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }
        catch { }

        return false;
    }

    public static string GetCleanCookieString()
    {
        if (!File.Exists(DefaultCookiesFilePath))
            return string.Empty;

        try
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in File.ReadAllLines(DefaultCookiesFilePath))
            {
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#')) continue;
                var cols = line.Split('\t');
                if (cols.Length >= 7 && !string.IsNullOrWhiteSpace(cols[5]) && !string.IsNullOrWhiteSpace(cols[6]))
                {
                    dict[cols[5]] = cols[6];
                }
            }
            return string.Join("; ", dict.Select(kv => $"{kv.Key}={kv.Value}"));
        }
        catch
        {
            return string.Empty;
        }
    }

    public Task<string?> LoginAndGetSessionAsync()
    {
        DisposeWarmWorker();
        _isInteractiveLoginActive = true;
        var tcs = new TaskCompletionSource<string?>();

        Application.Current.Dispatcher.Invoke(() =>
        {
            try
            {
                bool isDark = string.Equals(storageService.GetSettings().ThemeMode, "dark", StringComparison.OrdinalIgnoreCase);
                var bgRgb = isDark ? Color.FromRgb(16, 16, 16) : Color.FromRgb(255, 255, 255);

                var window = new Window
                {
                    Title = "Sign in to TikTok",
                    Width = 480,
                    Height = 700,
                    MinWidth = 400,
                    MinHeight = 540,
                    WindowStartupLocation = WindowStartupLocation.CenterScreen,
                    Background = new SolidColorBrush(bgRgb)
                };

                window.SourceInitialized += (_, _) =>
                {
                    var hwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
                    if (hwnd != IntPtr.Zero)
                    {
                        Interop.NativeMethods.ApplyDarkMode(hwnd, isDark);
                    }
                };

                if (Application.Current.MainWindow != null && Application.Current.MainWindow.IsVisible)
                {
                    window.Owner = Application.Current.MainWindow;
                }

                var webView = new WebView2
                {
                    DefaultBackgroundColor = isDark
                        ? System.Drawing.Color.FromArgb(255, 16, 16, 16)
                        : System.Drawing.Color.FromArgb(255, 255, 255, 255)
                };

                window.Content = webView;

                bool isDone = false;
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };

                async void CheckCookies(object? sender, EventArgs e)
                {
                    if (isDone) return;
                    try
                    {
                        if (webView.CoreWebView2 != null)
                        {
                            var cookies = await webView.CoreWebView2.CookieManager.GetCookiesAsync("https://www.tiktok.com");
                            var sessionCookie = cookies.FirstOrDefault(c => c.Name == "sessionid" || c.Name == "sessionid_ss" || c.Name == "sid_tt");
                            if (sessionCookie != null && !string.IsNullOrWhiteSpace(sessionCookie.Value) && sessionCookie.Value.Length > 5)
                            {
                                isDone = true;
                                timer.Stop();
                                var sid = sessionCookie.Value;

                                try
                                {
                                    ExportNetscapeCookies(cookies);
                                }
                                catch (Exception ex)
                                {
                                    Console.WriteLine($"[TikTokAuth] Export cookies error: {ex.Message}");
                                }

                                var settings = storageService.GetSettings();
                                settings.TikTokSessionId = sid;
                                storageService.SaveSettings(settings);

                                TikTokAccountShield.ResetCoolDown();
                                OnSessionChanged?.Invoke(sid);
                                tcs.TrySetResult(sid);

                                window.Close();
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[TikTokAuth] Cookie check error: {ex.Message}");
                    }
                }

                timer.Tick += CheckCookies;

                window.Loaded += async (s, e) =>
                {
                    try
                    {
                        Directory.CreateDirectory(WebViewProfileDirectory);

                        var env = await CoreWebView2Environment.CreateAsync(userDataFolder: WebViewProfileDirectory);
                        await webView.EnsureCoreWebView2Async(env);
                        webView.CoreWebView2.Profile.PreferredColorScheme = isDark
                            ? CoreWebView2PreferredColorScheme.Dark
                            : CoreWebView2PreferredColorScheme.Light;

                        webView.CoreWebView2.NavigationCompleted += (ns, ne) =>
                        {
                            CheckCookies(null, EventArgs.Empty);
                        };

                        webView.CoreWebView2.Navigate("https://www.tiktok.com/login");
                        timer.Start();
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[TikTokAuth] WebView2 error: {ex}");
                        timer.Stop();
                        MessageBox.Show(window,
                            $"Unable to open TikTok sign-in:\n\n{ex.Message}\n\nMake sure Microsoft Edge WebView2 Runtime is installed.",
                            "Sign-in Error",
                            MessageBoxButton.OK,
                            MessageBoxImage.Warning);
                        tcs.TrySetResult(null);
                        window.Close();
                    }
                };

                window.Closed += (s, e) =>
                {
                    timer.Stop();
                    _isInteractiveLoginActive = false;
                    if (!isDone)
                    {
                        var existing = storageService.GetSettings().TikTokSessionId;
                        tcs.TrySetResult(!string.IsNullOrWhiteSpace(existing) ? existing : null);
                    }
                };

                window.Show();
            }
            catch (Exception ex)
            {
                _isInteractiveLoginActive = false;
                Console.WriteLine($"[TikTokAuth] Window show error: {ex}");
                tcs.TrySetResult(null);
            }
        });

        return tcs.Task;
    }

    private static void ExportNetscapeCookies(IReadOnlyList<CoreWebView2Cookie> cookies)
    {
        var appData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NesiaDownloader"
        );
        Directory.CreateDirectory(appData);

        var sb = new StringBuilder();
        sb.AppendLine("# Netscape HTTP Cookie File");
        sb.AppendLine("# Created by Nesia Downloader TikTokAuthService");
        sb.AppendLine();

        foreach (var c in cookies)
        {
            var domain = c.Domain;
            if (!domain.StartsWith('.') && !domain.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                domain = "." + domain;
            }

            var flag = domain.StartsWith('.') ? "TRUE" : "FALSE";
            var path = string.IsNullOrEmpty(c.Path) ? "/" : c.Path;
            var secure = c.IsSecure ? "TRUE" : "FALSE";
            long expires = c.Expires != default ? (long)(c.Expires - DateTime.UnixEpoch).TotalSeconds : DateTimeOffset.UtcNow.AddYears(1).ToUnixTimeSeconds();
            if (expires <= 0) expires = DateTimeOffset.UtcNow.AddYears(1).ToUnixTimeSeconds();

            sb.AppendLine($"{domain}\t{flag}\t{path}\t{secure}\t{expires}\t{c.Name}\t{c.Value}");
        }

        File.WriteAllText(DefaultCookiesFilePath, sb.ToString(), new UTF8Encoding(false));
    }

    public async Task LogoutAsync()
    {
        DisposeWarmWorker();

        var settings = storageService.GetSettings();
        settings.TikTokSessionId = string.Empty;
        storageService.SaveSettings(settings);

        try
        {
            if (File.Exists(DefaultCookiesFilePath))
            {
                File.Delete(DefaultCookiesFilePath);
            }

            if (Directory.Exists(WebViewProfileDirectory))
            {
                try { Directory.Delete(WebViewProfileDirectory, true); } catch { }
            }
        }
        catch { }

        TikTokAccountShield.ResetCoolDown();
        OnSessionChanged?.Invoke(string.Empty);
        await Task.CompletedTask;
    }

    // =========================================================================
    // PERSISTENT WARM BACKGROUND WEBVIEW2 WORKER (SUB-SECOND INSPECT & SAFE API)
    // =========================================================================

    private static void TouchWarmWorkerActivity()
    {
        _warmLastUsedUtc = DateTime.UtcNow;
        if (_warmIdleTimer == null)
        {
            _warmIdleTimer = new System.Threading.Timer(_ =>
            {
                if (_warmReady && _warmLastUsedUtc != DateTime.MinValue &&
                    (DateTime.UtcNow - _warmLastUsedUtc) >= TimeSpan.FromMinutes(10))
                {
                    Console.WriteLine("[TikTokAuth.WarmWorker] Idle for 10m; disposing background worker to save RAM.");
                    DisposeWarmWorker();
                }
            }, null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
        }
    }

    public static void DisposeWarmWorker()
    {
        _warmReady = false;
        _warmLastUsedUtc = DateTime.MinValue;
        var idleTimer = Interlocked.Exchange(ref _warmIdleTimer, null);
        try { idleTimer?.Dispose(); } catch { }

        var pending = Interlocked.Exchange(ref _warmPendingResult, null);
        pending?.TrySetResult(null);

        var disp = Interlocked.Exchange(ref _warmDispatcher, null);
        var win = Interlocked.Exchange(ref _warmWindow, null);
        _warmWebView = null;

        if (disp != null)
        {
            try
            {
                disp.BeginInvoke(() =>
                {
                    try { win?.Close(); } catch { }
                    try { disp.InvokeShutdown(); } catch { }
                });
            }
            catch { }
        }
    }

    private static async Task<bool> EnsureWarmWorkerLockedAsync(CancellationToken ct)
    {
        if (_warmReady && _warmDispatcher != null && _warmWebView != null)
            return true;

        if (_isInteractiveLoginActive || !Directory.Exists(WebViewProfileDirectory))
            return false;

        DisposeWarmWorker();

        var readyTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            _warmDispatcher = dispatcher;
            dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    var env = await CoreWebView2Environment.CreateAsync(userDataFolder: WebViewProfileDirectory);
                    var webView = new WebView2();
                    var win = new Window
                    {
                        Width = 1280,
                        Height = 900,
                        Left = -15000,
                        Top = -15000,
                        WindowStyle = WindowStyle.None,
                        ShowInTaskbar = false,
                        ShowActivated = false,
                        Content = webView
                    };
                    win.Show();
                    await webView.EnsureCoreWebView2Async(env);

                    // Keep genuine Chromium asset loading intact for natural TikTok telemetry & anti-bot compliance
                    try
                    {
                        var cookies = await webView.CoreWebView2.CookieManager.GetCookiesAsync("https://www.tiktok.com");
                        if (cookies != null && cookies.Count > 0)
                        {
                            ExportNetscapeCookies(cookies);
                        }
                    }
                    catch { }

                    webView.CoreWebView2.WebMessageReceived += (_, e) =>
                    {
                        try
                        {
                            var msg = e.TryGetWebMessageAsString();
                            if (!string.IsNullOrWhiteSpace(msg))
                            {
                                var pending = Interlocked.Exchange(ref _warmPendingResult, null);
                                pending?.TrySetResult(msg);
                            }
                        }
                        catch { }
                    };

                    var navTcs = new TaskCompletionSource<bool>();
                    webView.CoreWebView2.NavigationCompleted += (_, e) => navTcs.TrySetResult(e.IsSuccess);
                    webView.CoreWebView2.Navigate("https://www.tiktok.com/");
                    await Task.WhenAny(navTcs.Task, Task.Delay(10000));

                    var src = webView.CoreWebView2.Source?.ToString() ?? "";
                    if (src.Contains("/login", StringComparison.OrdinalIgnoreCase) && !HasActiveWebViewSession())
                    {
                        try { win.Close(); } catch { }
                        readyTcs.TrySetResult(false);
                        dispatcher.InvokeShutdown();
                        return;
                    }

                    // Give TikTok's web runtime a short beat to initialize its native request signing hooks
                    await Task.Delay(650);

                    _warmWindow = win;
                    _warmWebView = webView;
                    _warmReady = true;
                    TouchWarmWorkerActivity();
                    Console.WriteLine("[TikTokAuth.WarmWorker] Persistent warm WebView2 ready on tiktok.com");
                    readyTcs.TrySetResult(true);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[TikTokAuth.WarmWorker] Boot error: {ex.Message}");
                    readyTcs.TrySetResult(false);
                    try { dispatcher.InvokeShutdown(); } catch { }
                }
            });

            Dispatcher.Run();
            _warmReady = false;
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();

        using var reg = ct.Register(() => readyTcs.TrySetResult(false));
        var completed = await Task.WhenAny(readyTcs.Task, Task.Delay(13000, ct));
        return completed == readyTcs.Task && await readyTcs.Task;
    }

    private static async Task<string?> ExecuteInWarmWorkerAsync(string jsScript, int timeoutMs, CancellationToken ct)
    {
        if (_isInteractiveLoginActive || !Directory.Exists(WebViewProfileDirectory))
            return null;

        if (TikTokAccountShield.IsUnderCoolDown())
        {
            var rem = TikTokAccountShield.GetRemainingCoolDownMinutes();
            throw new InvalidOperationException(
                $"TikTok Account Shield is active ({rem}m remaining) to protect your TikTok account. Reason: {TikTokAccountShield.GetLastCoolDownReason()}");
        }

        await WebViewLock.WaitAsync(ct);
        try
        {
            if (!await EnsureWarmWorkerLockedAsync(ct) || _warmDispatcher == null || _warmWebView == null)
                return null;

            TouchWarmWorkerActivity();

            var msgTcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            _warmPendingResult = msgTcs;

            _ = _warmDispatcher.InvokeAsync(async () =>
            {
                try
                {
                    if (_warmWebView?.CoreWebView2 != null)
                    {
                        await _warmWebView.CoreWebView2.ExecuteScriptAsync(jsScript);
                    }
                    else
                    {
                        msgTcs.TrySetResult(null);
                    }
                }
                catch
                {
                    msgTcs.TrySetResult(null);
                }
            });

            using var reg = ct.Register(() => msgTcs.TrySetCanceled(ct));
            var done = await Task.WhenAny(msgTcs.Task, Task.Delay(timeoutMs, ct));
            if (done == msgTcs.Task)
            {
                var resultJson = await msgTcs.Task;
                TouchWarmWorkerActivity();

                if (!string.IsNullOrWhiteSpace(resultJson) &&
                    resultJson.Contains("\"security_flag\":true", StringComparison.OrdinalIgnoreCase))
                {
                    var reason = "TikTok requested verification or rate-limited this session.";
                    try
                    {
                        using var doc = JsonDocument.Parse(resultJson);
                        if (doc.RootElement.TryGetProperty("error", out var errProp) && !string.IsNullOrWhiteSpace(errProp.GetString()))
                        {
                            reason = errProp.GetString()!;
                        }
                    }
                    catch { }

                    TikTokAccountShield.TripCircuitBreaker(reason, hours: 1);
                    DisposeWarmWorker();
                    throw new InvalidOperationException($"[TikTok Account Shield] {reason}");
                }

                return resultJson;
            }

            Interlocked.CompareExchange(ref _warmPendingResult, null, msgTcs);
            return null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[TikTokAuth.WarmWorker] Exec notice: {ex.Message}");
            DisposeWarmWorker();
            return null;
        }
        finally
        {
            WebViewLock.Release();
        }
    }

    private static string BuildWarmWorkerJsPrelude()
    {
        return @"
    function finish(obj) {
        var str = JSON.stringify(obj);
        try {
            if (window.chrome && window.chrome.webview && window.chrome.webview.postMessage) {
                window.chrome.webview.postMessage(str);
            }
        } catch (e) {}
    }
    function sleep(ms) { return new Promise(function(r) { setTimeout(r, ms); }); }
    function detectSecuritySignal(status, rawText, parsed) {
        if (status === 429) return 'TikTok rate-limited requests (HTTP 429). Account paused automatically for safety.';
        if (parsed && typeof parsed === 'object') {
            var code = parsed.statusCode !== undefined ? Number(parsed.statusCode) : (parsed.status_code !== undefined ? Number(parsed.status_code) : 0);
            if (code === 10000) return 'TikTok requested captcha or security verification. Open Settings -> Accounts to verify.';
            if (code === 2483 || code === 10202) return 'TikTok temporarily restricted this session. Open Settings -> Accounts to verify.';
        }
        if (rawText) {
            var low = rawText.substring(0, 800).toLowerCase();
            if (low.indexOf('verify_check') !== -1 || low.indexOf('tiktok-verify-page') !== -1) {
                return 'TikTok verification challenge detected. Open Settings -> Accounts to verify.';
            }
        }
        return '';
    }
    function buildWebParams(extra) {
        var p = new URLSearchParams();
        p.set('aid', '1988');
        p.set('app_language', navigator.language || 'en');
        p.set('app_name', 'tiktok_web');
        p.set('browser_language', navigator.language || 'en-US');
        p.set('browser_name', 'Mozilla');
        p.set('browser_online', 'true');
        p.set('browser_platform', 'Win32');
        p.set('channel', 'tiktok_web');
        p.set('cookie_enabled', 'true');
        p.set('device_platform', 'web_pc');
        p.set('os', 'windows');
        p.set('screen_height', String(screen.height || 1080));
        p.set('screen_width', String(screen.width || 1920));
        p.set('tz_name', (Intl && Intl.DateTimeFormat ? Intl.DateTimeFormat().resolvedOptions().timeZone : 'UTC') || 'UTC');
        if (extra) {
            for (var k in extra) {
                if (Object.prototype.hasOwnProperty.call(extra, k) && extra[k] !== undefined && extra[k] !== null) {
                    p.set(k, String(extra[k]));
                }
            }
        }
        return p.toString();
    }
    async function tikTokGet(url) {
        try {
            var r = await fetch(url, {
                method: 'GET',
                credentials: 'include',
                headers: { 'Accept': 'application/json, text/plain, */*' }
            });
            if (!r) return null;
            var txt = await r.text();
            var parsed = null;
            try { parsed = txt ? JSON.parse(txt) : null; } catch (e) {}
            var sec = detectSecuritySignal(r.status, txt, parsed);
            if (sec) throw { __secFlag: true, message: sec };
            if (!r.ok || !parsed) return null;
            return parsed;
        } catch (e) {
            if (e && e.__secFlag) throw e;
            return null;
        }
    }
    function pickImageFromNode(img) {
        if (!img) return '';
        if (img.imageURL && Array.isArray(img.imageURL.urlList) && img.imageURL.urlList.length > 0) return img.imageURL.urlList[0] || '';
        if (img.displayImage && Array.isArray(img.displayImage.urlList) && img.displayImage.urlList.length > 0) return img.displayImage.urlList[0] || '';
        if (img.thumbnail && Array.isArray(img.thumbnail.urlList) && img.thumbnail.urlList.length > 0) return img.thumbnail.urlList[0] || '';
        return '';
    }
    function pickVideoPlayUrl(v) {
        if (!v) return '';
        if (Array.isArray(v.bitrateInfo) && v.bitrateInfo.length > 0) {
            for (var bi = 0; bi < v.bitrateInfo.length; bi++) {
                var pa = v.bitrateInfo[bi] && v.bitrateInfo[bi].PlayAddr;
                if (pa && Array.isArray(pa.UrlList) && pa.UrlList.length > 0 && pa.UrlList[0]) {
                    return pa.UrlList[0];
                }
            }
        }
        return v.downloadAddr || v.playAddr || '';
    }
    function parseTikTokItem(node, fallbackUsername, forcedCategory) {
        if (!node || typeof node !== 'object') return null;
        var id = String(node.id || node.aweme_id || '');
        if (!id) return null;

        var uObj = node.author || {};
        var uname = (typeof uObj === 'string' ? uObj : (uObj.uniqueId || uObj.unique_id)) || fallbackUsername || '';
        var desc = (node.desc || '').trim();
        var ts = node.createTime ? Number(node.createTime) : 0;

        var images = [];
        var ip = node.imagePost || node.photomode;
        if (ip && Array.isArray(ip.images)) {
            for (var i = 0; i < ip.images.length; i++) {
                var iu = pickImageFromNode(ip.images[i]);
                if (iu) images.push(iu);
            }
        }

        var vObj = node.video || {};
        var cover = vObj.originCover || vObj.cover || vObj.dynamicCover || '';
        var playUrl = pickVideoPlayUrl(vObj);
        var isPhoto = images.length > 0;
        var isCar = images.length > 1;
        var thumb = isPhoto ? (images[0] || cover) : cover;
        var mediaUrl = isPhoto ? (images[0] || ('https://www.tiktok.com/@' + uname + '/photo/' + id)) : (playUrl || ('https://www.tiktok.com/@' + uname + '/video/' + id));
        var category = forcedCategory || (isPhoto ? 'Foto' : 'Reels');

        return {
            id: id,
            shortcode: id,
            title: desc ? desc.split('\n')[0].substring(0, 120) : (isPhoto ? 'TikTok Photo' : 'TikTok Video'),
            caption: desc,
            author: uname ? ('@' + uname.replace(/^@/, '')) : '@tiktok',
            thumbnail_url: thumb,
            media_url: mediaUrl,
            audio_url: (node.music && node.music.playUrl) ? node.music.playUrl : '',
            category: category,
            is_video: !isPhoto,
            is_carousel: isCar,
            carousel_count: isPhoto ? images.length : 1,
            carousel_urls: isPhoto ? images : (playUrl ? [playUrl] : []),
            date: ts > 0 ? new Date(ts * 1000).toISOString() : null
        };
    }
";
    }

    public static async Task<string?> ExtractProfileInBrowserJsAsync(string urlOrUsername, CancellationToken ct = default)
    {
        if (_isInteractiveLoginActive || !HasActiveWebViewSession())
            return null;

        var username = TikTokScraperEngine.ExtractUsername(urlOrUsername);
        if (string.IsNullOrWhiteSpace(username))
            return null;

        var userJson = JsonSerializer.Serialize(username);
        var prelude = BuildWarmWorkerJsPrelude();
        var jsScript = $@"
(function(targetUsername) {{
{prelude}
    (async function() {{
        try {{
            var detailUrl = '/api/user/detail/?' + buildWebParams({{ uniqueId: targetUsername }});
            var detail = await tikTokGet(detailUrl);
            var uInfo = detail && detail.userInfo;
            var uObj = uInfo && uInfo.user;
            var stObj = uInfo && uInfo.stats;
            if (!uObj || !uObj.secUid) {{
                finish({{ success: false, error: 'Profile detail unavailable in warm worker' }});
                return;
            }}

            var secUid = String(uObj.secUid || '');
            var authorId = String(uObj.id || uObj.uid || '');
            var uniqueId = String(uObj.uniqueId || targetUsername);

            // Natural human jitter before requesting initial feed page
            await sleep(280 + Math.floor(Math.random() * 240));

            var feedUrl = '/api/post/item_list/?' + buildWebParams({{
                secUid: secUid,
                cursor: '0',
                count: '30',
                coverFormat: '2'
            }});
            var feed = await tikTokGet(feedUrl);
            var items = [];
            var seen = {{}};
            if (feed && Array.isArray(feed.itemList)) {{
                for (var i = 0; i < feed.itemList.length; i++) {{
                    var parsed = parseTikTokItem(feed.itemList[i], uniqueId, null);
                    if (parsed && !seen[parsed.id]) {{
                        seen[parsed.id] = true;
                        items.push(parsed);
                    }}
                }}
            }}

            var nextCursor = (feed && feed.cursor !== undefined && feed.cursor !== null) ? String(feed.cursor) : '';
            var hasMore = Boolean(feed && feed.hasMore && nextCursor && nextCursor !== '0');

            finish({{
                success: items.length > 0 || Boolean(uObj.privateAccount),
                profile: {{
                    username: uniqueId,
                    nickname: String(uObj.nickname || uniqueId),
                    biography: String(uObj.signature || ''),
                    avatar_url: String(uObj.avatarLarger || uObj.avatarMedium || uObj.avatarThumb || ''),
                    sec_uid: secUid,
                    author_id: authorId,
                    followers_count: Number((stObj && stObj.followerCount) || 0),
                    following_count: Number((stObj && stObj.followingCount) || 0),
                    likes_count: Number((stObj && (stObj.heartCount || stObj.heart)) || 0),
                    video_count: Number((stObj && stObj.videoCount) || items.length),
                    is_verified: Boolean(uObj.verified),
                    is_private: Boolean(uObj.privateAccount),
                    has_session: true,
                    next_cursor: nextCursor,
                    has_more: hasMore,
                    items: items
                }}
            }});
        }} catch (err) {{
            if (err && err.__secFlag) {{
                finish({{ success: false, security_flag: true, error: String(err.message || 'TikTok verification required') }});
            }} else {{
                finish({{ success: false, error: String(err) }});
            }}
        }}
    }})();
}})({userJson});";

        return await ExecuteInWarmWorkerAsync(jsScript, 15000, ct);
    }

    public static async Task<string?> LoadMoreProfileFeedInBrowserAsync(
        string urlOrUsername,
        string secUid,
        string cursor,
        int count = 30,
        CancellationToken ct = default)
    {
        if (_isInteractiveLoginActive || !HasActiveWebViewSession() || string.IsNullOrWhiteSpace(secUid) || string.IsNullOrWhiteSpace(cursor))
            return null;

        var username = TikTokScraperEngine.ExtractUsername(urlOrUsername);
        var userJson = JsonSerializer.Serialize(username);
        var secJson = JsonSerializer.Serialize(secUid);
        var curJson = JsonSerializer.Serialize(cursor);
        var batchCount = Math.Clamp(count, 10, 35);
        var prelude = BuildWarmWorkerJsPrelude();

        var jsScript = $@"
(function(targetUsername, secUid, startCursor, batchCount) {{
{prelude}
    (async function() {{
        try {{
            await sleep(240 + Math.floor(Math.random() * 220));
            var feedUrl = '/api/post/item_list/?' + buildWebParams({{
                secUid: secUid,
                cursor: startCursor,
                count: String(batchCount),
                coverFormat: '2'
            }});
            var feed = await tikTokGet(feedUrl);
            var items = [];
            var seen = {{}};
            if (feed && Array.isArray(feed.itemList)) {{
                for (var i = 0; i < feed.itemList.length; i++) {{
                    var parsed = parseTikTokItem(feed.itemList[i], targetUsername, null);
                    if (parsed && !seen[parsed.id]) {{
                        seen[parsed.id] = true;
                        items.push(parsed);
                    }}
                }}
            }}
            var nextCursor = (feed && feed.cursor !== undefined && feed.cursor !== null) ? String(feed.cursor) : '';
            var hasMore = Boolean(feed && feed.hasMore && nextCursor && nextCursor !== startCursor);
            finish({{
                success: items.length > 0,
                items: items,
                next_cursor: nextCursor,
                has_more: hasMore
            }});
        }} catch (err) {{
            if (err && err.__secFlag) {{
                finish({{ success: false, security_flag: true, error: String(err.message || 'TikTok verification required') }});
            }} else {{
                finish({{ success: false, error: String(err) }});
            }}
        }}
    }})();
}})({userJson}, {secJson}, {curJson}, {batchCount});";

        return await ExecuteInWarmWorkerAsync(jsScript, 14000, ct);
    }

    public static async Task<string?> FetchStoriesInBrowserJsAsync(
        string username,
        string authorId,
        CancellationToken ct = default)
    {
        if (_isInteractiveLoginActive || !HasActiveWebViewSession() || string.IsNullOrWhiteSpace(authorId))
            return null;

        var cleanUser = TikTokScraperEngine.ExtractUsername(username);
        var userJson = JsonSerializer.Serialize(cleanUser);
        var uidJson = JsonSerializer.Serialize(authorId);
        var prelude = BuildWarmWorkerJsPrelude();

        var jsScript = $@"
(function(targetUsername, authorId) {{
{prelude}
    (async function() {{
        try {{
            var items = [];
            var seen = {{}};
            var cursor = '0';
            for (var page = 0; page < 3; page++) {{
                if (page > 0) await sleep(480 + Math.floor(Math.random() * 340));
                var url = '/api/story/item_list/?' + buildWebParams({{
                    authorId: authorId,
                    cursor: cursor,
                    count: '30',
                    loadBackward: 'false'
                }});
                var data = await tikTokGet(url);
                if (!data) break;
                if (Array.isArray(data.itemList)) {{
                    for (var i = 0; i < data.itemList.length; i++) {{
                        var parsed = parseTikTokItem(data.itemList[i], targetUsername, 'Story');
                        if (parsed && !seen[parsed.id]) {{
                            seen[parsed.id] = true;
                            items.push(parsed);
                        }}
                    }}
                }}
                var nextCur = (data.MaxCursor !== undefined && data.MaxCursor !== null) ? String(data.MaxCursor) : '';
                if (data.HasMoreAfter && nextCur && nextCur !== cursor) {{
                    cursor = nextCur;
                }} else {{
                    break;
                }}
            }}

            if (items.length === 0) {{
                await sleep(320 + Math.floor(Math.random() * 240));
                var bUrl = '/api/story/batch/item_list/?' + buildWebParams({{
                    authorIds: authorId,
                    storyCallScene: '2'
                }});
                var bData = await tikTokGet(bUrl);
                if (bData && Array.isArray(bData.batchStoryItemLists)) {{
                    for (var bi = 0; bi < bData.batchStoryItemLists.length; bi++) {{
                        var list = bData.batchStoryItemLists[bi] && bData.batchStoryItemLists[bi].itemList;
                        if (!Array.isArray(list)) continue;
                        for (var si = 0; si < list.length; si++) {{
                            var p = parseTikTokItem(list[si], targetUsername, 'Story');
                            if (p && !seen[p.id]) {{
                                seen[p.id] = true;
                                items.push(p);
                            }}
                        }}
                    }}
                }}
            }}

            finish({{ success: true, items: items }});
        }} catch (err) {{
            if (err && err.__secFlag) {{
                finish({{ success: false, security_flag: true, items: [], error: String(err.message || 'TikTok verification required') }});
            }} else {{
                finish({{ success: false, items: [], error: String(err) }});
            }}
        }}
    }})();
}})({userJson}, {uidJson});";

        return await ExecuteInWarmWorkerAsync(jsScript, 18000, ct);
    }

    public static async Task<string?> ExtractPostInBrowserJsAsync(string urlOrItemId, CancellationToken ct = default)
    {
        if (_isInteractiveLoginActive || !HasActiveWebViewSession())
            return null;

        var m = Regex.Match(urlOrItemId ?? string.Empty, @"/(?:video|photo|story)/(\d+)", RegexOptions.IgnoreCase);
        var itemId = m.Success ? m.Groups[1].Value : (Regex.IsMatch((urlOrItemId ?? string.Empty).Trim(), @"^\d+$") ? urlOrItemId!.Trim() : string.Empty);
        if (string.IsNullOrWhiteSpace(itemId))
            return null;

        var idJson = JsonSerializer.Serialize(itemId);
        var prelude = BuildWarmWorkerJsPrelude();

        var jsScript = $@"
(function(targetItemId) {{
{prelude}
    (async function() {{
        try {{
            var url = '/api/item/detail/?' + buildWebParams({{ itemId: targetItemId }});
            var data = await tikTokGet(url);
            var itemStruct = data && data.itemInfo && data.itemInfo.itemStruct;
            if (!itemStruct) {{
                finish({{ success: false, error: 'Item detail not found in warm worker' }});
                return;
            }}
            var parsed = parseTikTokItem(itemStruct, '', null);
            if (!parsed) {{
                finish({{ success: false, error: 'Unable to parse item detail' }});
                return;
            }}
            finish({{ success: true, item: parsed }});
        }} catch (err) {{
            if (err && err.__secFlag) {{
                finish({{ success: false, security_flag: true, error: String(err.message || 'TikTok verification required') }});
            }} else {{
                finish({{ success: false, error: String(err) }});
            }}
        }}
    }})();
}})({idJson});";

        return await ExecuteInWarmWorkerAsync(jsScript, 12000, ct);
    }
}
