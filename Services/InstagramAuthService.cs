using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using NesiaDownloader.Models;

namespace NesiaDownloader.Services;

public interface IInstagramAuthService
{
    Task<string?> LoginAndGetSessionIdAsync();
    Task LogoutAsync();
    Task ClearSessionAsync() => LogoutAsync();
    bool IsLoggedIn { get; }
    string? CurrentSessionId { get; }
    string? CookiesFilePath { get; }
    event Action<string>? OnSessionChanged;
}

public sealed class InstagramAuthService(IStorageService storageService) : IInstagramAuthService
{
    private static readonly SemaphoreSlim WebViewLock = new(1, 1);
    private static volatile bool _isInteractiveLoginActive;

    public event Action<string>? OnSessionChanged;

    public string? CurrentSessionId => storageService.GetSettings().InstagramSessionId;

    public bool IsLoggedIn => !string.IsNullOrWhiteSpace(CurrentSessionId) || HasActiveWebViewSession();

    public static string AppDataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NesiaDownloader"
    );

    public static string WebViewProfileDirectory => Path.Combine(
        AppDataDirectory,
        "InstagramAuthWebView"
    );

    public static string DefaultCookiesFilePath => Path.Combine(
        AppDataDirectory,
        "cookies_instagram.txt"
    );

    public static string WwwClaimFilePath => Path.Combine(
        AppDataDirectory,
        "ig_www_claim.txt"
    );

    public string? CookiesFilePath => File.Exists(DefaultCookiesFilePath) ? DefaultCookiesFilePath : null;

    public static bool HasActiveWebViewSession()
    {
        return Directory.Exists(WebViewProfileDirectory);
    }

    public static string GetSavedWwwClaim()
    {
        try
        {
            if (File.Exists(WwwClaimFilePath))
            {
                var val = File.ReadAllText(WwwClaimFilePath).Trim();
                if (val.StartsWith("hmac.", StringComparison.OrdinalIgnoreCase))
                    return val;
            }
        }
        catch { }
        return "0";
    }

    public static void SaveWwwClaim(string? claim)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(claim) && claim.StartsWith("hmac.", StringComparison.OrdinalIgnoreCase))
            {
                Directory.CreateDirectory(AppDataDirectory);
                File.WriteAllText(WwwClaimFilePath, claim.Trim(), new UTF8Encoding(false));
            }
        }
        catch { }
    }

    public Task<string?> LoginAndGetSessionIdAsync()
    {
        DisposeWarmWorker();
        var tcs = new TaskCompletionSource<string?>();

        Application.Current.Dispatcher.Invoke(() =>
        {
            try
            {
                _isInteractiveLoginActive = true;

                bool isDark = string.Equals(storageService.GetSettings().ThemeMode, "dark", StringComparison.OrdinalIgnoreCase);
                var bgRgb = isDark ? Color.FromRgb(16, 16, 16) : Color.FromRgb(255, 255, 255);
                var barBgRgb = isDark ? Color.FromRgb(18, 18, 18) : Color.FromRgb(250, 250, 250);
                var borderRgb = isDark ? Color.FromRgb(38, 38, 38) : Color.FromRgb(228, 228, 231);
                var inkPrimaryRgb = isDark ? Color.FromRgb(244, 244, 245) : Color.FromRgb(9, 9, 11);
                var inkMutedRgb = isDark ? Color.FromRgb(161, 161, 170) : Color.FromRgb(82, 82, 91);

                var window = new Window
                {
                    Title = "Sign in to Instagram",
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

                var grid = new Grid();
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                var webView = new WebView2
                {
                    DefaultBackgroundColor = isDark
                        ? System.Drawing.Color.FromArgb(255, 16, 16, 16)
                        : System.Drawing.Color.FromArgb(255, 255, 255, 255)
                };
                Grid.SetRow(webView, 0);
                grid.Children.Add(webView);

                // Contextual minimal footer bar (hidden during normal fresh sign-in)
                var footerBar = new Border
                {
                    Background = new SolidColorBrush(barBgRgb),
                    BorderBrush = new SolidColorBrush(borderRgb),
                    BorderThickness = new Thickness(0, 1, 0, 0),
                    Padding = new Thickness(14, 10, 14, 10),
                    Visibility = Visibility.Collapsed
                };

                var footerGrid = new Grid();
                footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var statusText = new TextBlock
                {
                    Text = string.Empty,
                    FontSize = 12,
                    Foreground = new SolidColorBrush(inkMutedRgb),
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 10, 0)
                };
                Grid.SetColumn(statusText, 0);
                footerGrid.Children.Add(statusText);

                var resetBtn = new Button
                {
                    Content = "Switch account",
                    FontSize = 12,
                    Padding = new Thickness(10, 5, 10, 5),
                    Margin = new Thickness(0, 0, 6, 0),
                    Background = Brushes.Transparent,
                    Foreground = new SolidColorBrush(inkMutedRgb),
                    BorderThickness = new Thickness(0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Cursor = System.Windows.Input.Cursors.Hand
                };
                Grid.SetColumn(resetBtn, 1);
                footerGrid.Children.Add(resetBtn);

                var confirmBtn = new Button
                {
                    Content = "Done",
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    Padding = new Thickness(14, 5, 14, 5),
                    Background = new SolidColorBrush(inkPrimaryRgb),
                    Foreground = new SolidColorBrush(bgRgb),
                    BorderThickness = new Thickness(0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Cursor = System.Windows.Input.Cursors.Hand,
                    Visibility = Visibility.Collapsed
                };
                Grid.SetColumn(confirmBtn, 2);
                footerGrid.Children.Add(confirmBtn);

                footerBar.Child = footerGrid;
                Grid.SetRow(footerBar, 1);
                grid.Children.Add(footerBar);

                window.Content = grid;

                bool isDone = false;
                bool hasCompletedInitialNav = false;
                int authenticatedHomeTicks = 0;
                string latestCapturedClaim = GetSavedWwwClaim();
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };

                async Task CompleteLoginFlowAsync()
                {
                    if (isDone || webView.CoreWebView2 == null) return;
                    try
                    {
                        var cookies = await webView.CoreWebView2.CookieManager.GetCookiesAsync("https://www.instagram.com");
                        var sessionCookie = cookies.FirstOrDefault(c => c.Name == "sessionid");
                        if (sessionCookie == null || string.IsNullOrWhiteSpace(sessionCookie.Value) || sessionCookie.Value.Length <= 5)
                            return;

                        isDone = true;
                        timer.Stop();

                        try
                        {
                            var claimJson = await webView.CoreWebView2.ExecuteScriptAsync(
                                "(function(){ try { return window.sessionStorage.getItem('www-claim-v2') || ''; } catch(e){ return ''; } })()");
                            if (!string.IsNullOrWhiteSpace(claimJson))
                            {
                                var unescaped = JsonSerializer.Deserialize<string>(claimJson);
                                if (!string.IsNullOrWhiteSpace(unescaped) && unescaped.StartsWith("hmac.", StringComparison.OrdinalIgnoreCase))
                                {
                                    latestCapturedClaim = unescaped;
                                }
                            }
                        }
                        catch { }

                        SaveWwwClaim(latestCapturedClaim);

                        try
                        {
                            ExportNetscapeCookies(cookies);
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"[InstagramAuth] Export cookies error: {ex.Message}");
                        }

                        var fullCookieStr = string.Join("; ", cookies.Select(c => $"{c.Name}={c.Value}"));
                        var settings = storageService.GetSettings();
                        settings.InstagramSessionId = fullCookieStr;
                        storageService.SaveSettings(settings);

                        MetaAccountShield.ResetCoolDown();
                        OnSessionChanged?.Invoke(fullCookieStr);
                        tcs.TrySetResult(fullCookieStr);

                        window.Close();
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[InstagramAuth] CompleteLoginFlow error: {ex.Message}");
                    }
                }

                confirmBtn.Click += async (cs, ce) =>
                {
                    await CompleteLoginFlowAsync();
                };

                resetBtn.Click += (rs, re) =>
                {
                    try
                    {
                        if (webView.CoreWebView2 != null)
                        {
                            authenticatedHomeTicks = 0;
                            confirmBtn.Visibility = Visibility.Collapsed;
                            footerBar.Visibility = Visibility.Collapsed;
                            webView.CoreWebView2.CookieManager.DeleteAllCookies();
                            webView.CoreWebView2.Navigate("https://www.instagram.com/accounts/login/");
                        }
                    }
                    catch { }
                };

                async void CheckCookies(object? sender, EventArgs e)
                {
                    if (isDone || !hasCompletedInitialNav) return;
                    try
                    {
                        if (webView.CoreWebView2 != null)
                        {
                            var currentUrl = webView.CoreWebView2.Source?.ToString() ?? "";
                            if (string.IsNullOrEmpty(currentUrl) || currentUrl.Equals("about:blank", StringComparison.OrdinalIgnoreCase))
                            {
                                return;
                            }

                            if (currentUrl.Contains("/accounts/suspended", StringComparison.OrdinalIgnoreCase) ||
                                currentUrl.Contains("/challenge", StringComparison.OrdinalIgnoreCase))
                            {
                                confirmBtn.Visibility = Visibility.Collapsed;
                                statusText.Text = "Complete verification to continue.";
                                footerBar.Visibility = Visibility.Visible;
                                return;
                            }

                            if (currentUrl.Contains("/accounts/login", StringComparison.OrdinalIgnoreCase) ||
                                currentUrl.Contains("/accounts/emailsignup", StringComparison.OrdinalIgnoreCase) ||
                                currentUrl.Contains("/consent/", StringComparison.OrdinalIgnoreCase) ||
                                currentUrl.Contains("/two_factor", StringComparison.OrdinalIgnoreCase))
                            {
                                confirmBtn.Visibility = Visibility.Collapsed;
                                footerBar.Visibility = Visibility.Collapsed;
                                return;
                            }

                            var cookies = await webView.CoreWebView2.CookieManager.GetCookiesAsync("https://www.instagram.com");
                            var sessionCookie = cookies.FirstOrDefault(c => c.Name == "sessionid");
                            var dsUserCookie = cookies.FirstOrDefault(c => c.Name == "ds_user_id");

                            if (sessionCookie != null && !string.IsNullOrWhiteSpace(sessionCookie.Value) && sessionCookie.Value.Length > 5 &&
                                dsUserCookie != null && !string.IsNullOrWhiteSpace(dsUserCookie.Value))
                            {
                                confirmBtn.Visibility = Visibility.Visible;

                                // Langsung cadangkan cookie & sesi begitu sessionid valid terdeteksi
                                // sehingga jika pengguna menutup jendela (X) saat di halaman OneTap, sesi tetap tersimpan
                                try
                                {
                                    ExportNetscapeCookies(cookies);
                                    var fullCookieStr = string.Join("; ", cookies.Select(c => $"{c.Name}={c.Value}"));
                                    var settings = storageService.GetSettings();
                                    if (settings.InstagramSessionId != fullCookieStr)
                                    {
                                        settings.InstagramSessionId = fullCookieStr;
                                        storageService.SaveSettings(settings);
                                        MetaAccountShield.ResetCoolDown();
                                        OnSessionChanged?.Invoke(fullCookieStr);
                                    }
                                }
                                catch { }

                                string stateJson = "{}";
                                try
                                {
                                    var rawJs = await webView.CoreWebView2.ExecuteScriptAsync(@"
                                        (function() {
                                            try {
                                                var claim = window.sessionStorage.getItem('www-claim-v2') || '';
                                                var path = window.location.pathname || '';
                                                var isOneTap = path.indexOf('/accounts/onetap') !== -1;
                                                var hasHomeUi = !!document.querySelector('svg[aria-label=""Home""], svg[aria-label=""Beranda""], nav, [role=""navigation""]');
                                                return JSON.stringify({ claim: claim, path: path, isOneTap: isOneTap, hasHomeUi: hasHomeUi });
                                            } catch(e) { return '{}'; }
                                        })()
                                    ");
                                    if (!string.IsNullOrWhiteSpace(rawJs))
                                    {
                                        stateJson = JsonSerializer.Deserialize<string>(rawJs) ?? "{}";
                                    }
                                }
                                catch { }

                                using var stateDoc = JsonDocument.Parse(stateJson);
                                var sRoot = stateDoc.RootElement;
                                var claim = sRoot.TryGetProperty("claim", out var cp) ? cp.GetString() ?? "" : "";
                                var path = sRoot.TryGetProperty("path", out var pp) ? pp.GetString() ?? "" : "";
                                var isOneTap = sRoot.TryGetProperty("isOneTap", out var otp) && otp.GetBoolean();
                                var hasHomeUi = sRoot.TryGetProperty("hasHomeUi", out var hup) && hup.GetBoolean();

                                if (!string.IsNullOrWhiteSpace(claim) && claim.StartsWith("hmac.", StringComparison.OrdinalIgnoreCase))
                                {
                                    latestCapturedClaim = claim;
                                }

                                if (isOneTap)
                                {
                                    statusText.Text = "Signed in. Click Done to continue.";
                                    confirmBtn.Visibility = Visibility.Visible;
                                    footerBar.Visibility = Visibility.Visible;
                                    return;
                                }

                                if (path == "/" || hasHomeUi)
                                {
                                    authenticatedHomeTicks++;
                                    statusText.Text = "Saving session...";
                                    confirmBtn.Visibility = Visibility.Visible;
                                    footerBar.Visibility = Visibility.Visible;

                                    if (authenticatedHomeTicks >= 2 || latestCapturedClaim.StartsWith("hmac.", StringComparison.OrdinalIgnoreCase))
                                    {
                                        await CompleteLoginFlowAsync();
                                    }
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[InstagramAuth] Cookie check error: {ex.Message}");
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

                        webView.CoreWebView2.WebResourceResponseReceived += (rs, re) =>
                        {
                            try
                            {
                                if (re.Response.Headers.Contains("x-ig-set-www-claim"))
                                {
                                    var cl = re.Response.Headers.GetHeader("x-ig-set-www-claim");
                                    if (!string.IsNullOrWhiteSpace(cl) && cl.StartsWith("hmac.", StringComparison.OrdinalIgnoreCase))
                                    {
                                        latestCapturedClaim = cl;
                                        SaveWwwClaim(cl);
                                    }
                                }
                            }
                            catch { }
                        };

                        webView.CoreWebView2.NavigationCompleted += (ns, ne) =>
                        {
                            hasCompletedInitialNav = true;
                            CheckCookies(null, EventArgs.Empty);
                        };

                        webView.CoreWebView2.Navigate("https://www.instagram.com/");
                        timer.Start();
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[InstagramAuth] WebView2 error: {ex}");
                        timer.Stop();
                        MessageBox.Show(window,
                            $"Unable to open Instagram sign-in:\n\n{ex.Message}\n\nMake sure Microsoft Edge WebView2 Runtime is installed.",
                            "Sign-in Error",
                            MessageBoxButton.OK,
                            MessageBoxImage.Warning);
                        tcs.TrySetResult(null);
                        window.Close();
                    }
                };

                window.Closed += (s, e) =>
                {
                    _isInteractiveLoginActive = false;
                    timer.Stop();
                    if (!isDone)
                    {
                        var existing = storageService.GetSettings().InstagramSessionId;
                        tcs.TrySetResult(!string.IsNullOrWhiteSpace(existing) ? existing : null);
                    }
                };

                window.Show();
            }
            catch (Exception ex)
            {
                _isInteractiveLoginActive = false;
                Console.WriteLine($"[InstagramAuth] Window show error: {ex}");
                tcs.TrySetResult(null);
            }
        });

        return tcs.Task;
    }

    public async Task LogoutAsync()
    {
        DisposeWarmWorker();
        var settings = storageService.GetSettings();
        settings.InstagramSessionId = string.Empty;
        storageService.SaveSettings(settings);

        try
        {
            if (File.Exists(DefaultCookiesFilePath))
            {
                File.Delete(DefaultCookiesFilePath);
            }
            if (File.Exists(WwwClaimFilePath))
            {
                File.Delete(WwwClaimFilePath);
            }

            if (Directory.Exists(WebViewProfileDirectory))
            {
                try { Directory.Delete(WebViewProfileDirectory, true); } catch { }
            }
        }
        catch { }

        OnSessionChanged?.Invoke(string.Empty);
        await Task.CompletedTask;
    }

    private static void ExportNetscapeCookies(IReadOnlyList<CoreWebView2Cookie> cookies)
    {
        Directory.CreateDirectory(AppDataDirectory);

        var sb = new StringBuilder();
        sb.AppendLine("# Netscape HTTP Cookie File");
        sb.AppendLine("# Created by Nesia Downloader InstagramAuthService");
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

    public static string GetCleanCookieString()
    {
        if (!File.Exists(DefaultCookiesFilePath)) return string.Empty;

        try
        {
            var dict = new Dictionary<string, string>();
            foreach (var line in File.ReadAllLines(DefaultCookiesFilePath))
            {
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#')) continue;
                var parts = line.Split('\t');
                if (parts.Length >= 7)
                {
                    dict[parts[5]] = parts[6];
                }
            }
            return string.Join("; ", dict.Select(kv => $"{kv.Key}={kv.Value}"));
        }
        catch
        {
            return string.Empty;
        }
    }

    // =========================================================================
    // PERSISTENT WARM BACKGROUND WEBVIEW2 WORKER (SUB-SECOND INSPECT & SCROLL)
    // =========================================================================
    private static Dispatcher? _warmDispatcher;
    private static Window? _warmWindow;
    private static WebView2? _warmWebView;
    private static TaskCompletionSource<string?>? _warmPendingResult;
    private static volatile bool _warmReady;
    private static DateTime _warmLastUsedUtc = DateTime.MinValue;
    private static System.Threading.Timer? _warmIdleTimer;

    // Centralized Instagram Relay GraphQL doc_ids (single source of truth)
    private const string DocIdProfilePosts = "29156678094015645";
    private const string DocIdProfilePostsConnection = "28544666141895803";
    private const string DocIdProfilePostsFallback = "29658130283778926";
    private const string DocIdProfilePageContent = "26397506853214807";
    private const string DocIdStoriesAndHighlights = "28449850404637481";
    private const string DocIdHighlightsTray = "26970053832668570";
    private const string DocIdPostShortcodeWebInfo = "27128499623469141";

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
                    Console.WriteLine("[InstagramAuth.WarmWorker] Idle for 10m; disposing background worker to save RAM.");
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

        var readyTcs = new TaskCompletionSource<bool>();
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
                        Width = 800,
                        Height = 600,
                        Left = -15000,
                        Top = -15000,
                        WindowStyle = WindowStyle.None,
                        ShowInTaskbar = false,
                        ShowActivated = false,
                        Content = webView
                    };
                    win.Show();
                    await webView.EnsureCoreWebView2Async(env);

                    // Keep CSS, Fonts, and Images intact so Meta client telemetry sees a 100% genuine browser
                    // Only skip heavy background video/audio streams inside the hidden worker
                    webView.CoreWebView2.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Media);
                    webView.CoreWebView2.WebResourceRequested += (_, args) =>
                    {
                        try
                        {
                            args.Response = webView.CoreWebView2.Environment.CreateWebResourceResponse(null, 204, "No Content", "");
                        }
                        catch { }
                    };

                    var cookies = await webView.CoreWebView2.CookieManager.GetCookiesAsync("https://www.instagram.com");
                    var sessionCookie = cookies.FirstOrDefault(c => c.Name == "sessionid");
                    if (sessionCookie == null || string.IsNullOrWhiteSpace(sessionCookie.Value) || sessionCookie.Value.Length <= 5)
                    {
                        try { win.Close(); } catch { }
                        readyTcs.TrySetResult(false);
                        dispatcher.InvokeShutdown();
                        return;
                    }

                    webView.CoreWebView2.WebResourceResponseReceived += (_, e) =>
                    {
                        try
                        {
                            if (e.Response.Headers.Contains("x-ig-set-www-claim"))
                            {
                                var cl = e.Response.Headers.GetHeader("x-ig-set-www-claim");
                                if (!string.IsNullOrWhiteSpace(cl) && cl.StartsWith("hmac.", StringComparison.OrdinalIgnoreCase))
                                {
                                    SaveWwwClaim(cl);
                                }
                            }
                        }
                        catch { }
                    };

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
                    webView.CoreWebView2.Navigate("https://www.instagram.com/");
                    await Task.WhenAny(navTcs.Task, Task.Delay(9000));

                    var src = webView.CoreWebView2.Source?.ToString() ?? "";
                    if (src.Contains("/accounts/login", StringComparison.OrdinalIgnoreCase) ||
                        src.Contains("/accounts/suspended", StringComparison.OrdinalIgnoreCase) ||
                        src.Contains("/challenge/", StringComparison.OrdinalIgnoreCase))
                    {
                        try { win.Close(); } catch { }
                        readyTcs.TrySetResult(false);
                        dispatcher.InvokeShutdown();
                        return;
                    }

                    _warmWindow = win;
                    _warmWebView = webView;
                    _warmReady = true;
                    Console.WriteLine("[InstagramAuth.WarmWorker] Persistent warm WebView2 ready on instagram.com");
                    readyTcs.TrySetResult(true);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[InstagramAuth.WarmWorker] Boot error: {ex.Message}");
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
        var completed = await Task.WhenAny(readyTcs.Task, Task.Delay(11000, ct));
        return completed == readyTcs.Task && await readyTcs.Task;
    }

    private static async Task<string?> ExecuteInWarmWorkerAsync(string jsScript, int timeoutMs, CancellationToken ct)
    {
        if (_isInteractiveLoginActive || !Directory.Exists(WebViewProfileDirectory))
            return null;

        if (MetaAccountShield.IsUnderCoolDown())
        {
            var rem = MetaAccountShield.GetRemainingCoolDownMinutes();
            throw new InvalidOperationException($"Meta Account Shield is active ({rem}m remaining) to protect your Instagram account. Reason: {MetaAccountShield.GetLastCoolDownReason()}");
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

                // Check for Meta rate-limit / challenge security signals returned by Warm Worker
                if (!string.IsNullOrWhiteSpace(resultJson) &&
                    resultJson.Contains("\"security_flag\":true", StringComparison.OrdinalIgnoreCase))
                {
                    var reason = "Instagram requested verification or rate-limited this session.";
                    try
                    {
                        using var doc = JsonDocument.Parse(resultJson);
                        if (doc.RootElement.TryGetProperty("error", out var errProp) && !string.IsNullOrWhiteSpace(errProp.GetString()))
                        {
                            reason = errProp.GetString()!;
                        }
                    }
                    catch { }

                    MetaAccountShield.TripCircuitBreaker(reason, hours: 1);
                    DisposeWarmWorker();
                    throw new InvalidOperationException($"[Meta Account Shield] {reason}");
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
            Console.WriteLine($"[InstagramAuth.WarmWorker] Exec notice: {ex.Message}");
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
        return $@"
    var IG_DOC_IDS = {{
        profilePosts: '{DocIdProfilePosts}',
        profilePostsConn: '{DocIdProfilePostsConnection}',
        profilePostsFallback: '{DocIdProfilePostsFallback}',
        profilePageContent: '{DocIdProfilePageContent}',
        storiesAndHighlights: '{DocIdStoriesAndHighlights}',
        highlightsTray: '{DocIdHighlightsTray}',
        postShortcodeWebInfo: '{DocIdPostShortcodeWebInfo}'
    }};
    function finish(obj) {{
        var str = JSON.stringify(obj);
        try {{
            if (window.chrome && window.chrome.webview && window.chrome.webview.postMessage) {{
                window.chrome.webview.postMessage(str);
            }}
        }} catch (e) {{}}
    }}
    function sleep(ms) {{ return new Promise(function(r) {{ setTimeout(r, ms); }}); }}
    function getCookieValue(name) {{
        var m = document.cookie.match(new RegExp('(?:^|;\\s*)' + name + '=([^;]*)'));
        return m ? decodeURIComponent(m[1]) : '';
    }}
    function getLsdToken() {{
        try {{
            if (typeof window.require === 'function') {{
                var lMod = window.require('LSD');
                if (lMod && lMod.token) return lMod.token;
            }}
        }} catch (e) {{}}
        try {{
            var inp = document.querySelector('input[name=""lsd""]');
            if (inp && inp.value) return inp.value;
            var html = document.documentElement.innerHTML || '';
            var m = html.match(/""LSD""\s*,\s*\[\]\s*,\s*\{{\s*""token""\s*:\s*""([^""]+)""/) || html.match(/""lsd""\s*:\s*""([^""]+)""/);
            if (m && m[1]) return m[1];
        }} catch (e) {{}}
        return 'AVqbxe3J_YA';
    }}
    function getFbDtsg() {{
        try {{
            if (typeof window.require === 'function') {{
                var d1 = window.require('DTSGInitialData');
                if (d1 && d1.token) return d1.token;
                var d2 = window.require('DTSG');
                if (d2 && typeof d2.getToken === 'function') return d2.getToken();
            }}
        }} catch (e) {{}}
        try {{
            var html = document.documentElement.innerHTML || '';
            var m = html.match(/""DTSGInitialData""\s*,\s*\[\]\s*,\s*\{{\s*""token""\s*:\s*""([^""]+)""/) || html.match(/""fb_dtsg""\s*:\s*""([^""]+)""/);
            if (m && m[1]) return m[1];
        }} catch (e) {{}}
        return '';
    }}
    function pickImg(n) {{
        if (!n) return '';
        if (n.image_versions2 && Array.isArray(n.image_versions2.candidates) && n.image_versions2.candidates.length > 0) return n.image_versions2.candidates[0].url || '';
        return n.display_url || n.thumbnail_src || n.display_uri || '';
    }}
    function pickVid(n) {{
        if (!n) return '';
        if (Array.isArray(n.video_versions) && n.video_versions.length > 0) return n.video_versions[0].url || '';
        return n.video_url || '';
    }}
    function shortcodeToMediaId(shortcode) {{
        try {{
            if (!shortcode) return '';
            var alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_';
            var id = BigInt(0);
            for (var i = 0; i < shortcode.length; i++) {{
                var v = alphabet.indexOf(shortcode[i]);
                if (v === -1) return '';
                id = (id * BigInt(64)) + BigInt(v);
            }}
            return id.toString();
        }} catch (e) {{
            return '';
        }}
    }}
    function detectSecuritySignal(status, rawText) {{
        if (status === 429) return 'Instagram rate-limited requests (HTTP 429). Account paused automatically for safety.';
        if (!rawText) return '';
        var low = rawText.substring(0, 600).toLowerCase();
        if (low.indexOf('checkpoint_required') !== -1 || low.indexOf('challenge_required') !== -1) {{
            return 'Instagram requested a security checkpoint. Open Settings -> Accounts to verify.';
        }}
        if (low.indexOf('feedback_required') !== -1) {{
            return 'Instagram temporarily restricted automated actions (feedback_required). Account paused for safety.';
        }}
        return '';
    }}
    function createIgClient(initialClaim) {{
        var csrf = getCookieValue('csrftoken');
        var lsd = getLsdToken();
        var fbDtsg = getFbDtsg();
        var claim = initialClaim || '0';

        function baseHeaders(isPost, friendlyName) {{
            var h = {{
                'Accept': '*/*',
                'X-IG-App-ID': '936619743392459',
                'X-ASBD-ID': '129477',
                'X-Requested-With': 'XMLHttpRequest',
                'X-IG-WWW-Claim': claim
            }};
            if (csrf) h['X-CSRFToken'] = csrf;
            if (isPost) {{
                h['Content-Type'] = 'application/x-www-form-urlencoded';
                if (lsd) h['X-FB-LSD'] = lsd;
                if (friendlyName) h['X-FB-Friendly-Name'] = friendlyName;
            }}
            return h;
        }}

        async function igGet(url) {{
            try {{
                var r = await fetch(url, {{ method: 'GET', credentials: 'include', headers: baseHeaders(false) }});
                if (!r) return null;
                var t = await r.text();
                var sec = detectSecuritySignal(r.status, t);
                if (sec) throw {{ __secFlag: true, message: sec }};
                if (!r.ok) return null;
                if (t.indexOf('for (;;);') === 0) t = t.substring(9);
                return JSON.parse(t);
            }} catch (e) {{ if (e && e.__secFlag) throw e; return null; }}
        }}

        async function igGql(friendlyName, docId, varsObj) {{
            try {{
                var p = new URLSearchParams();
                p.set('__user', '0');
                p.set('__a', '1');
                p.set('__req', 'b');
                if (fbDtsg) p.set('fb_dtsg', fbDtsg);
                if (lsd) p.set('lsd', lsd);
                p.set('fb_api_caller_class', 'RelayModern');
                p.set('fb_api_req_friendly_name', friendlyName);
                p.set('variables', JSON.stringify(varsObj));
                p.set('server_timestamps', 'true');
                p.set('doc_id', String(docId));
                var r = await fetch('/graphql/query', {{
                    method: 'POST',
                    credentials: 'include',
                    headers: baseHeaders(true, friendlyName),
                    body: p.toString()
                }});
                if (!r) return null;
                var t = await r.text();
                var sec = detectSecuritySignal(r.status, t);
                if (sec) throw {{ __secFlag: true, message: sec }};
                if (!r.ok) return null;
                if (t.indexOf('for (;;);') === 0) t = t.substring(9);
                return JSON.parse(t);
            }} catch (e) {{ if (e && e.__secFlag) throw e; return null; }}
        }}

        return {{ igGet: igGet, igGql: igGql }};
    }}
";
    }

    private static string BuildFastWarmProfileScript(string targetUsername, int maxPosts, string initialClaim)
    {
        var userJson = JsonSerializer.Serialize(targetUsername);
        var claimJson = JsonSerializer.Serialize(initialClaim ?? "0");
        var initialTarget = Math.Min(maxPosts > 0 ? maxPosts : 24, 24);
        var prelude = BuildWarmWorkerJsPrelude();

        return $@"
(function(targetUsername, targetInitialFeed, initialClaim) {{
{prelude}
    (async function() {{
        try {{
            var ig = createIgClient(initialClaim);
            var igGet = ig.igGet;
            var igGql = ig.igGql;

            var userId = '';
            var fullName = targetUsername;
            var biography = '';
            var profilePic = '';
            var followersCount = 0;
            var followingCount = 0;
            var postsCount = 0;
            var isPrivate = false;
            var items = [];
            var seen = {{}};
            var nextCursor = '';
            var hasMore = false;

            function addItem(obj) {{
                if (!obj || !obj.id) return;
                var k = obj.category + ':' + obj.id;
                if (seen[k]) return;
                seen[k] = true;
                items.push(obj);
            }}

            function parseFeedNode(rawNode, idxHint) {{
                var node = rawNode && (rawNode.node || rawNode.media || rawNode);
                if (!node || typeof node !== 'object') return;
                var pk = String(node.pk || node.id || '');
                if (pk.indexOf('_') !== -1) pk = pk.split('_')[0];
                var code = String(node.code || node.shortcode || '');
                if (!pk && !code) return;
                var thumb = pickImg(node);
                var vid = pickVid(node);
                var isCarousel = false;
                var carouselUrls = [];
                if (node.edge_sidecar_to_children && Array.isArray(node.edge_sidecar_to_children.edges) && node.edge_sidecar_to_children.edges.length > 0) {{
                    isCarousel = true;
                    for (var c = 0; c < node.edge_sidecar_to_children.edges.length; c++) {{
                        var cn = node.edge_sidecar_to_children.edges[c].node || node.edge_sidecar_to_children.edges[c];
                        var bc = pickVid(cn) || pickImg(cn);
                        if (bc) carouselUrls.push(bc);
                        if (!thumb) thumb = pickImg(cn);
                    }}
                }} else if (Array.isArray(node.carousel_media) && node.carousel_media.length > 0) {{
                    isCarousel = true;
                    for (var k = 0; k < node.carousel_media.length; k++) {{
                        var sn = node.carousel_media[k];
                        var bs = pickVid(sn) || pickImg(sn);
                        if (bs) carouselUrls.push(bs);
                        if (!thumb) thumb = pickImg(sn);
                    }}
                }}
                if (!thumb && !vid && carouselUrls.length === 0) return;
                var isVid = Boolean(node.is_video || node.media_type === 2 || node.product_type === 'clips' || node.__typename === 'GraphVideo' || node.__typename === 'XDTGraphVideo' || vid);
                var mediaUrl = isVid ? (vid || thumb) : (thumb || vid);
                if (!isCarousel && mediaUrl) carouselUrls = [mediaUrl];
                var cap = '';
                if (node.caption && typeof node.caption === 'object' && node.caption.text) cap = node.caption.text;
                else if (typeof node.caption === 'string') cap = node.caption;
                else if (node.edge_media_to_caption && Array.isArray(node.edge_media_to_caption.edges) && node.edge_media_to_caption.edges.length > 0) {{
                    cap = (node.edge_media_to_caption.edges[0].node && node.edge_media_to_caption.edges[0].node.text) || '';
                }}
                if (node.user && typeof node.user === 'object') {{
                    var nuId = String(node.user.pk || node.user.id || '');
                    if (!userId && /^\d+$/.test(nuId)) userId = nuId;
                    if (!profilePic) profilePic = (node.user.hd_profile_pic_url_info && node.user.hd_profile_pic_url_info.url) || node.user.profile_pic_url || '';
                    if (node.user.full_name && fullName === targetUsername) fullName = node.user.full_name;
                }}
                var ts = node.taken_at_timestamp || node.taken_at || node.created_at;
                addItem({{
                    id: pk || code,
                    shortcode: code || pk,
                    title: cap ? cap.split('\n')[0].substring(0, 80) : ('Post ' + idxHint),
                    thumbnail_url: thumb || mediaUrl,
                    media_url: mediaUrl,
                    category: isVid ? 'Reels' : 'Foto',
                    is_video: isVid,
                    is_carousel: isCarousel && carouselUrls.length > 1,
                    carousel_count: carouselUrls.length > 0 ? carouselUrls.length : 1,
                    carousel_urls: carouselUrls,
                    date: ts ? new Date(Number(ts) * 1000).toISOString() : null
                }});
            }}

            function buildFeedVars(afterCursor) {{
                var v = {{
                    data: {{
                        count: 12,
                        include_reel_media_seen_timestamp: true,
                        include_relationship_info: true,
                        latest_besties_reel_media: true,
                        latest_reel_media: true
                    }},
                    username: targetUsername,
                    __relay_internal__pv__PolarisMultiCaptionCarouselEnabledrelayprovider: false,
                    __relay_internal__pv__PolarisShortDramaEnabledrelayprovider: false,
                    __relay_internal__pv__PolarisSEOIsCrawlerrelayprovider: false,
                    __relay_internal__pv__PolarisThreadsStyleCommentsEnabledrelayprovider: false,
                    __relay_internal__pv__PolarisReelsRecoDebugOverlayEnabledrelayprovider: false,
                    __relay_internal__pv__PolarisIsLoggedInrelayprovider: true,
                    __relay_internal__pv__PolarisShareSheetV3relayprovider: true
                }};
                if (afterCursor) {{
                    v.after = afterCursor;
                    v.before = null;
                    v.first = 12;
                    v.last = null;
                    v.include_multi_captions = false;
                }}
                return v;
            }}

            // WAVE 1 (PARALLEL): Profile Info + Feed Page 1
            var w1 = await Promise.all([
                igGet('/api/v1/users/web_profile_info/?username=' + encodeURIComponent(targetUsername)),
                igGql('PolarisProfilePostsQuery', IG_DOC_IDS.profilePosts, buildFeedVars(null))
            ]);
            var wp = w1[0];
            var p1 = w1[1];

            if (wp && wp.data && wp.data.user) {{
                var u = wp.data.user;
                if (u.id && /^\d+$/.test(String(u.id))) userId = String(u.id);
                if (u.full_name) fullName = u.full_name;
                if (u.biography) biography = u.biography;
                profilePic = u.profile_pic_url_hd || u.profile_pic_url || profilePic;
                if (u.edge_followed_by && typeof u.edge_followed_by.count === 'number') followersCount = u.edge_followed_by.count;
                if (u.edge_follow && typeof u.edge_follow.count === 'number') followingCount = u.edge_follow.count;
                if (u.edge_owner_to_timeline_media && typeof u.edge_owner_to_timeline_media.count === 'number') postsCount = u.edge_owner_to_timeline_media.count;
                isPrivate = Boolean(u.is_private);
            }}

            var conn1 = p1 && p1.data && (p1.data.xdt_api__v1__feed__user_timeline_graphql_connection ||
                        (p1.data.user ? (p1.data.user.edge_owner_to_timeline_media || p1.data.user.timeline) : null));
            if (conn1 && Array.isArray(conn1.edges)) {{
                for (var e1 = 0; e1 < conn1.edges.length; e1++) parseFeedNode(conn1.edges[e1], items.length + 1);
                var pi1 = conn1.page_info || {{}};
                nextCursor = pi1.end_cursor ? String(pi1.end_cursor) : '';
                hasMore = Boolean(pi1.has_next_page && nextCursor);
            }}

            if (items.length === 0 && wp && wp.data && wp.data.user && wp.data.user.edge_owner_to_timeline_media && Array.isArray(wp.data.user.edge_owner_to_timeline_media.edges)) {{
                var wpEdges = wp.data.user.edge_owner_to_timeline_media.edges;
                for (var we = 0; we < wpEdges.length; we++) parseFeedNode(wpEdges[we], items.length + 1);
            }}

            // WAVE 2 (SAFE ANTI-DETECTION): Natural human jitter before Story + Highlight Tray + Profile Stats (if web_profile_info was empty)
            await new Promise(function(r) {{ setTimeout(r, 320 + Math.floor(Math.random() * 280)); }});
            var profileInfoPromise = (userId && (postsCount === 0 || followersCount === 0))
                ? igGql('PolarisProfilePageContentQuery', IG_DOC_IDS.profilePageContent, {{
                    id: String(userId),
                    render_surface: 'PROFILE'
                  }})
                : Promise.resolve(null);
            var storyPromise = userId
                ? igGql('PolarisStoriesV3ReelPageStandaloneQuery', IG_DOC_IDS.storiesAndHighlights, {{
                    is_highlight: false,
                    media_id: null,
                    reel_ids_arr: [String(userId)],
                    __relay_internal__pv__PolarisCommunityNoteStoriesLabelEnabledrelayprovider: false
                  }})
                : Promise.resolve(null);
            var hlTrayPromise = userId
                ? igGql('PolarisProfileStoryHighlightsTrayContentQuery', IG_DOC_IDS.highlightsTray, {{ user_id: String(userId) }})
                : Promise.resolve(null);

            var w2 = await Promise.all([storyPromise, hlTrayPromise, profileInfoPromise]);
            var stRes = w2[0];
            var hlRes = w2[1];
            var piRes = w2[2];

            if (piRes && piRes.data && piRes.data.user) {{
                var pu = piRes.data.user;
                if (typeof pu.media_count === 'number' && pu.media_count > 0) postsCount = pu.media_count;
                if (typeof pu.follower_count === 'number' && pu.follower_count > 0) followersCount = pu.follower_count;
                if (typeof pu.following_count === 'number' && pu.following_count > 0) followingCount = pu.following_count;
                if (pu.full_name && fullName === targetUsername) fullName = pu.full_name;
                if (pu.biography && !biography) biography = pu.biography;
                if (!profilePic) profilePic = (pu.hd_profile_pic_url_info && pu.hd_profile_pic_url_info.url) || pu.profile_pic_url || '';
                if (typeof pu.is_private === 'boolean') isPrivate = pu.is_private;
            }}

            if (stRes && stRes.data) {{
                var stConn = stRes.data.xdt_api__v1__feed__reels_media || stRes.data;
                var stArr = stConn.reels_media || [];
                if (stArr.length > 0 && Array.isArray(stArr[0].items)) {{
                    for (var si = 0; si < stArr[0].items.length; si++) {{
                        var sNode = stArr[0].items[si];
                        var spk = String((sNode && (sNode.pk || sNode.id)) || '');
                        if (spk.indexOf('_') !== -1) spk = spk.split('_')[0];
                        var sThumb = pickImg(sNode);
                        var sVid = pickVid(sNode);
                        if (!spk || (!sThumb && !sVid)) continue;
                        var sIsVid = Boolean(sVid || sNode.media_type === 2 || sNode.is_video);
                        var sMedia = sIsVid ? (sVid || sThumb) : (sThumb || sVid);
                        var sTs = sNode.taken_at || sNode.taken_at_timestamp;
                        addItem({{
                            id: spk,
                            shortcode: spk,
                            title: 'Story #' + (si + 1),
                            thumbnail_url: sThumb || sMedia,
                            media_url: sMedia,
                            category: 'Story',
                            is_video: sIsVid,
                            is_carousel: false,
                            carousel_count: 1,
                            carousel_urls: [sMedia],
                            date: sTs ? new Date(Number(sTs) * 1000).toISOString() : null
                        }});
                    }}
                }}
            }}

            var pendingHlIds = [];
            var highlightTitles = {{}};
            if (hlRes && hlRes.data) {{
                var hlObj = hlRes.data.highlights || hlRes.data.xdt_api__v1__highlights__profile_tray || (hlRes.data.user && hlRes.data.user.edge_highlight_reels);
                var hlNodes = (hlObj && (hlObj.edges || hlObj.tray)) || [];
                for (var hi = 0; hi < hlNodes.length && hi < 60; hi++) {{
                    var hn = hlNodes[hi].node || hlNodes[hi];
                    if (!hn) continue;
                    var hid = String(hn.id || '');
                    if (!hid) continue;
                    if (hid.indexOf('highlight:') !== 0) hid = 'highlight:' + hid;
                    pendingHlIds.push(hid);
                    highlightTitles[hid] = hn.title || 'Highlight';
                }}
            }}

            if (postsCount === 0) {{
                postsCount = items.filter(function(i) {{ return i.category === 'Foto' || i.category === 'Reels'; }}).length;
            }}

            finish({{
                success: items.length > 0 || isPrivate,
                profile: {{
                    username: '@' + targetUsername,
                    user_id: userId || '',
                    full_name: fullName || targetUsername,
                    biography: biography || '',
                    profile_pic_url: profilePic || '',
                    followers_count: followersCount,
                    following_count: followingCount,
                    posts_count: postsCount,
                    is_private: isPrivate,
                    has_session: true,
                    next_cursor: nextCursor || '',
                    has_more: Boolean(hasMore && nextCursor),
                    pending_highlight_ids: pendingHlIds,
                    highlight_titles: highlightTitles,
                    items: items
                }},
                items: items
            }});
        }} catch (err) {{
            if (err && err.__secFlag) {{
                finish({{ success: false, security_flag: true, error: String(err.message || 'Instagram security checkpoint') }});
            }} else {{
                finish({{ success: false, error: String(err) }});
            }}
        }}
    }})();
}})({userJson}, {initialTarget}, {claimJson});";
    }

    /// <summary>
    /// Mengekstrak profil Instagram (Info Profil, Postingan Feed, Reels, Story Aktif, dan Highlight)
    /// 100% menggunakan JavaScript di dalam konteks browser WebView2 asli tempat pengguna login.
    /// Cookie sesi tidak pernah keluar ke HttpClient/.NET/Python sehingga aman dari peringatan Meta.
    /// </summary>
    public static async Task<string?> ExtractProfileInBrowserJsAsync(
        string urlOrUsername,
        int maxPosts = 100,
        CancellationToken ct = default)
    {
        if (_isInteractiveLoginActive || !Directory.Exists(WebViewProfileDirectory))
            return null;

        var cleanUser = urlOrUsername.Trim().TrimStart('@').Trim('/');
        if (cleanUser.Contains("instagram.com", StringComparison.OrdinalIgnoreCase))
        {
            var m = System.Text.RegularExpressions.Regex.Match(cleanUser, @"instagram\.com/([^/?#]+)");
            if (m.Success) cleanUser = m.Groups[1].Value;
        }
        if (string.IsNullOrWhiteSpace(cleanUser))
            return null;

        // FAST PATH: Execute directly inside the already-warm WebView2 worker (~0.5-0.9s, 0ms cold boot!)
        try
        {
            var fastScript = BuildFastWarmProfileScript(cleanUser, maxPosts, GetSavedWwwClaim());
            var fastJson = await ExecuteInWarmWorkerAsync(fastScript, 12000, ct);
            if (!string.IsNullOrWhiteSpace(fastJson) && fastJson.Contains("\"success\":true", StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine($"[InstagramAuth.WarmWorker] Fast-path profile extracted for @{cleanUser}");
                return fastJson;
            }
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
            Console.WriteLine($"[InstagramAuth.WarmWorker] Fast-path fallback notice: {ex.Message}");
        }

        await WebViewLock.WaitAsync(ct);
        try
        {
            var tcs = new TaskCompletionSource<string?>();
            var thread = new Thread(() =>
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                dispatcher.InvokeAsync(async () =>
                {
                    Window? win = null;
                    try
                    {
                        var env = await CoreWebView2Environment.CreateAsync(userDataFolder: WebViewProfileDirectory);
                        var webView = new WebView2();
                        win = new Window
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

                        // Pastikan sesi login benar-benar ada di dalam browser WebView2
                        var cookies = await webView.CoreWebView2.CookieManager.GetCookiesAsync("https://www.instagram.com");
                        var sessionCookie = cookies.FirstOrDefault(c => c.Name == "sessionid");
                        if (sessionCookie == null || string.IsNullOrWhiteSpace(sessionCookie.Value) || sessionCookie.Value.Length <= 5)
                        {
                            Console.WriteLine("[InstagramAuth.InBrowserJS] Tidak ada cookie sessionid aktif di WebView2.");
                            tcs.TrySetResult(null);
                            return;
                        }

                        try { ExportNetscapeCookies(cookies); } catch { }

                        var interceptedPayloads = new ConcurrentQueue<string>();
                        var capturedClaim = GetSavedWwwClaim();

                        webView.CoreWebView2.WebResourceResponseReceived += async (s, e) =>
                        {
                            try
                            {
                                if (e.Response.Headers.Contains("x-ig-set-www-claim"))
                                {
                                    var cl = e.Response.Headers.GetHeader("x-ig-set-www-claim");
                                    if (!string.IsNullOrWhiteSpace(cl) && cl.StartsWith("hmac.", StringComparison.OrdinalIgnoreCase))
                                    {
                                        capturedClaim = cl;
                                        SaveWwwClaim(cl);
                                    }
                                }

                                var uri = e.Request.Uri;
                                if (uri.Contains("graphql", StringComparison.OrdinalIgnoreCase) ||
                                    uri.Contains("web_profile_info", StringComparison.OrdinalIgnoreCase) ||
                                    uri.Contains("user_timeline", StringComparison.OrdinalIgnoreCase) ||
                                    uri.Contains("highlights", StringComparison.OrdinalIgnoreCase) ||
                                    uri.Contains("reels_media", StringComparison.OrdinalIgnoreCase) ||
                                    uri.Contains("/api/v1/feed/user", StringComparison.OrdinalIgnoreCase) ||
                                    uri.Contains("/api/v1/clips/user", StringComparison.OrdinalIgnoreCase))
                                {
                                    var stream = await e.Response.GetContentAsync();
                                    if (stream != null)
                                    {
                                        using var reader = new StreamReader(stream);
                                        var content = await reader.ReadToEndAsync();
                                        if (!string.IsNullOrWhiteSpace(content) && content.Length > 20)
                                        {
                                            interceptedPayloads.Enqueue(content);
                                        }
                                    }
                                }
                            }
                            catch { }
                        };

                        var scriptDoneTcs = new TaskCompletionSource<string?>();
                        webView.CoreWebView2.WebMessageReceived += (s, e) =>
                        {
                            try
                            {
                                var msg = e.TryGetWebMessageAsString();
                                if (!string.IsNullOrWhiteSpace(msg))
                                {
                                    scriptDoneTcs.TrySetResult(msg);
                                }
                            }
                            catch { }
                        };

                        var navTcs = new TaskCompletionSource<bool>();
                        webView.CoreWebView2.NavigationCompleted += (s, e) =>
                        {
                            navTcs.TrySetResult(e.IsSuccess);
                        };

                        var profileUrl = $"https://www.instagram.com/{cleanUser}/";
                        Console.WriteLine($"[InstagramAuth.InBrowserJS] Navigating in-browser to {profileUrl} ...");
                        webView.CoreWebView2.Navigate(profileUrl);

                        await Task.WhenAny(navTcs.Task, Task.Delay(10000));

                        // Tunggu singkat hingga payload Relay awal terintersep (maks 900ms, keluar lebih cepat jika sudah ada)
                        for (int w = 0; w < 9; w++)
                        {
                            await Task.Delay(100);
                            if (w >= 3 && !interceptedPayloads.IsEmpty)
                                break;
                        }

                        var currentUrl = webView.CoreWebView2.Source?.ToString() ?? "";
                        if (currentUrl.Contains("/accounts/suspended", StringComparison.OrdinalIgnoreCase) ||
                            currentUrl.Contains("/challenge/", StringComparison.OrdinalIgnoreCase))
                        {
                            MetaAccountShield.TripCircuitBreaker("Akun meminta penyelesaian challenge/verifikasi di Instagram.", hours: 1);
                            tcs.TrySetResult(JsonSerializer.Serialize(new
                            {
                                success = false,
                                security_flag = true,
                                error = "Akun Instagram Anda sedang meminta verifikasi keamanan. Buka menu Pengaturan -> Login Instagram untuk menyelesaikan verifikasi."
                            }));
                            return;
                        }

                        if (currentUrl.Contains("/accounts/login", StringComparison.OrdinalIgnoreCase))
                        {
                            Console.WriteLine("[InstagramAuth.InBrowserJS] Redirected to /accounts/login.");
                            tcs.TrySetResult(null);
                            return;
                        }

                        var payloadsArray = interceptedPayloads.ToArray();
                        var jsInvocation = BuildInBrowserProfileExtractorScript(cleanUser, maxPosts, capturedClaim, payloadsArray);

                        await webView.CoreWebView2.ExecuteScriptAsync(jsInvocation);

                        // Tunggu hingga skrip async in-browser selesai (via WebMessageReceived atau polling __igExtractorDone)
                        for (int i = 0; i < 70; i++)
                        {
                            if (scriptDoneTcs.Task.IsCompleted)
                                break;

                            await Task.Delay(350);

                            try
                            {
                                var checkRaw = await webView.CoreWebView2.ExecuteScriptAsync(
                                    "window.__igExtractorDone ? window.__igExtractorResult : ''");
                                if (!string.IsNullOrWhiteSpace(checkRaw) && checkRaw != "\"\"" && checkRaw != "null")
                                {
                                    var unescaped = JsonSerializer.Deserialize<string>(checkRaw);
                                    if (!string.IsNullOrWhiteSpace(unescaped))
                                    {
                                        scriptDoneTcs.TrySetResult(unescaped);
                                        break;
                                    }
                                }
                            }
                            catch { }
                        }

                        try
                        {
                            var latestClaimRaw = await webView.CoreWebView2.ExecuteScriptAsync(
                                "(function(){ try { return window.sessionStorage.getItem('www-claim-v2') || ''; } catch(e){ return ''; } })()");
                            if (!string.IsNullOrWhiteSpace(latestClaimRaw))
                            {
                                var cl = JsonSerializer.Deserialize<string>(latestClaimRaw);
                                SaveWwwClaim(cl);
                            }
                        }
                        catch { }

                        if (scriptDoneTcs.Task.IsCompleted)
                        {
                            tcs.TrySetResult(await scriptDoneTcs.Task);
                        }
                        else
                        {
                            tcs.TrySetResult(null);
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[InstagramAuth.InBrowserJS] Error: {ex.Message}");
                        tcs.TrySetResult(null);
                    }
                    finally
                    {
                        try { win?.Close(); } catch { }
                        dispatcher.InvokeShutdown();
                    }
                });
                Dispatcher.Run();
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();

            var completed = await Task.WhenAny(tcs.Task, Task.Delay(35000, ct));
            if (completed == tcs.Task)
            {
                return await tcs.Task;
            }
            return null;
        }
        finally
        {
            WebViewLock.Release();
        }
    }

    /// <summary>
    /// Mengekstrak postingan Instagram (Single Foto, Video/Reel, maupun Carousel multi-slide 1080p)
    /// 100% menggunakan JavaScript di dalam konteks browser WebView2 asli tempat pengguna login.
    /// Memperoleh seluruh slide beresolusi penuh asli dari respons GraphQL resmi.
    /// </summary>
    public static async Task<string?> ExtractPostInBrowserJsAsync(
        string urlOrShortcode,
        CancellationToken ct = default)
    {
        if (_isInteractiveLoginActive || !Directory.Exists(WebViewProfileDirectory))
            return null;

        var m = System.Text.RegularExpressions.Regex.Match(
            urlOrShortcode,
            @"(?:/p/|/reel/|/reels/|/tv/|/share/p/|/share/reel/|/share/)([A-Za-z0-9_-]+)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var shortcode = m.Success ? m.Groups[1].Value : urlOrShortcode.Trim().Trim('/');
        if (shortcode.Contains('?')) shortcode = shortcode.Substring(0, shortcode.IndexOf('?'));
        if (shortcode.Contains('/')) shortcode = shortcode.Substring(shortcode.LastIndexOf('/') + 1);

        if (string.IsNullOrWhiteSpace(shortcode))
            return null;

        // FAST PATH: Gunakan Persistent Warm Background WebView2 Worker (~0.5-1s, bebas cold-boot, dilindungi MetaAccountShield)
        bool isShareRedirect = urlOrShortcode.Contains("/share/", StringComparison.OrdinalIgnoreCase);
        if (!isShareRedirect)
        {
            var warmScript = BuildFastWarmPostScript(shortcode, GetSavedWwwClaim());
            var warmJson = await ExecuteInWarmWorkerAsync(warmScript, 12000, ct);
            if (!string.IsNullOrWhiteSpace(warmJson) &&
                warmJson.Contains("\"success\":true", StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine($"[InstagramAuth.WarmWorker] Fast post inspect succeeded for {shortcode}.");
                return warmJson;
            }
        }

        if (MetaAccountShield.IsUnderCoolDown())
            return null;

        await WebViewLock.WaitAsync(ct);
        try
        {
            var tcs = new TaskCompletionSource<string?>();
            var thread = new Thread(() =>
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                dispatcher.InvokeAsync(async () =>
                {
                    Window? win = null;
                    try
                    {
                        var env = await CoreWebView2Environment.CreateAsync(userDataFolder: WebViewProfileDirectory);
                        var webView = new WebView2();
                        win = new Window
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

                        var cookies = await webView.CoreWebView2.CookieManager.GetCookiesAsync("https://www.instagram.com");
                        try { ExportNetscapeCookies(cookies); } catch { }

                        var interceptedPayloads = new System.Collections.Concurrent.ConcurrentQueue<string>();

                        webView.CoreWebView2.WebResourceResponseReceived += async (s, e) =>
                        {
                            try
                            {
                                var uri = e.Request.Uri;
                                if (uri.Contains("graphql", StringComparison.OrdinalIgnoreCase) ||
                                    uri.Contains("web_info", StringComparison.OrdinalIgnoreCase) ||
                                    uri.Contains("xdt_api__v1__media", StringComparison.OrdinalIgnoreCase) ||
                                    uri.Contains("/api/v1/media/", StringComparison.OrdinalIgnoreCase))
                                {
                                    var stream = await e.Response.GetContentAsync();
                                    if (stream != null)
                                    {
                                        using var reader = new StreamReader(stream);
                                        var content = await reader.ReadToEndAsync();
                                        if (!string.IsNullOrWhiteSpace(content) && content.Length > 20)
                                        {
                                            interceptedPayloads.Enqueue(content);
                                        }
                                    }
                                }
                            }
                            catch { }
                        };

                        var scriptDoneTcs = new TaskCompletionSource<string?>();
                        webView.CoreWebView2.WebMessageReceived += (s, e) =>
                        {
                            try
                            {
                                var msg = e.TryGetWebMessageAsString();
                                if (!string.IsNullOrWhiteSpace(msg))
                                {
                                    scriptDoneTcs.TrySetResult(msg);
                                }
                            }
                            catch { }
                        };

                        var navTcs = new TaskCompletionSource<bool>();
                        webView.CoreWebView2.NavigationCompleted += (s, e) =>
                        {
                            navTcs.TrySetResult(e.IsSuccess);
                        };

                        var postUrl = $"https://www.instagram.com/p/{shortcode}/";
                        Console.WriteLine($"[InstagramAuth.InBrowserJS] Navigating in-browser to {postUrl} ...");
                        webView.CoreWebView2.Navigate(postUrl);

                        await Task.WhenAny(navTcs.Task, Task.Delay(10000));

                        // Beri waktu 1.8 detik agar bundle React/Relay Instagram mengeksekusi query awal secara natural
                        await Task.Delay(1800);

                        var currentUrl = webView.CoreWebView2.Source?.ToString() ?? "";
                        if (currentUrl.Contains("/accounts/suspended", StringComparison.OrdinalIgnoreCase) ||
                            currentUrl.Contains("/challenge/", StringComparison.OrdinalIgnoreCase))
                        {
                            Console.WriteLine("[InstagramAuth.InBrowserJS] Challenge or suspension detected.");
                            tcs.TrySetResult(null);
                            return;
                        }

                        var payloadsArray = interceptedPayloads.ToArray();
                        var jsInvocation = BuildInBrowserPostExtractorScript(shortcode, payloadsArray);

                        await webView.CoreWebView2.ExecuteScriptAsync(jsInvocation);

                        // Tunggu hingga skrip async in-browser selesai
                        for (int i = 0; i < 50; i++)
                        {
                            if (scriptDoneTcs.Task.IsCompleted)
                                break;

                            await Task.Delay(300);
                        }

                        if (scriptDoneTcs.Task.IsCompleted)
                        {
                            tcs.TrySetResult(await scriptDoneTcs.Task);
                        }
                        else
                        {
                            tcs.TrySetResult(null);
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[InstagramAuth.InBrowserJS] Post Error: {ex.Message}");
                        tcs.TrySetResult(null);
                    }
                    finally
                    {
                        try { win?.Close(); } catch { }
                        dispatcher.InvokeShutdown();
                    }
                });
                Dispatcher.Run();
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();

            var completed = await Task.WhenAny(tcs.Task, Task.Delay(25000, ct));
            if (completed == tcs.Task)
            {
                return await tcs.Task;
            }
            return null;
        }
        finally
        {
            WebViewLock.Release();
        }
    }

    private static string BuildFastWarmPostScript(string targetShortcode, string initialClaim)
    {
        var scJson = JsonSerializer.Serialize(targetShortcode);
        var claimJson = JsonSerializer.Serialize(initialClaim ?? "0");
        var prelude = BuildWarmWorkerJsPrelude();

        return $@"
(function(targetShortcode, initialClaim) {{
{prelude}
    function buildResultFromItem(item) {{
        var isCar = Boolean(item.carousel_media && Array.isArray(item.carousel_media) && item.carousel_media.length > 1);
        var carItems = [];
        var downloadUrls = [];
        var thumb = '';
        var isVid = Boolean(item.media_type === 2 || item.product_type === 'clips' || (item.video_versions && item.video_versions.length > 0));

        if (isCar) {{
            for (var ci = 0; ci < item.carousel_media.length; ci++) {{
                var sub = item.carousel_media[ci];
                var subIsVid = Boolean(sub.media_type === 2 || (sub.video_versions && sub.video_versions.length > 0));
                var subThumb = pickImg(sub);
                var subVid = pickVid(sub);
                var subMedia = subIsVid ? (subVid || subThumb) : (subThumb || subVid);
                if (subMedia) downloadUrls.push(subMedia);
                carItems.push({{
                    index: ci + 1,
                    thumbnail_url: subThumb || subMedia,
                    media_url: subMedia,
                    is_video: subIsVid,
                    is_selected: true
                }});
            }}
            if (carItems.length > 0) thumb = carItems[0].thumbnail_url;
        }} else {{
            thumb = pickImg(item);
            var vid = pickVid(item);
            if (isVid && vid) downloadUrls.push(vid);
            else if (thumb) downloadUrls.push(thumb);
        }}

        var caption = (item.caption && item.caption.text) ? item.caption.text : '';
        var username = (item.user && item.user.username) ? item.user.username : ((item.owner && item.owner.username) ? item.owner.username : '');
        var author = username ? ('@' + username) : '@instagram';
        var title = caption ? caption.split('\n')[0].substring(0, 120) : ('Instagram - ' + targetShortcode);

        return {{
            success: downloadUrls.length > 0 || Boolean(thumb),
            shortcode: targetShortcode,
            title: title,
            caption: caption,
            author: author,
            is_video: isVid,
            thumbnail_url: thumb,
            content_type: isCar ? 'Carousel' : (isVid ? 'Reel' : 'Postingan'),
            is_carousel: isCar,
            carousel_items: carItems,
            download_urls: downloadUrls
        }};
    }}

    (async function() {{
        try {{
            var ig = createIgClient(initialClaim);

            // 1. Primary GraphQL Relay query (PolarisPostActionLoadPostQueryQuery)
            var gData = await ig.igGql('PolarisPostActionLoadPostQueryQuery', IG_DOC_IDS.postShortcodeWebInfo, {{
                shortcode: targetShortcode,
                __relay_internal__pv__PolarisAIGMMediaWebLabelEnabledrelayprovider: false
            }});
            var webInfo = gData && gData.data && gData.data.xdt_api__v1__media__shortcode__web_info;
            if (webInfo && Array.isArray(webInfo.items) && webInfo.items.length > 0) {{
                finish(buildResultFromItem(webInfo.items[0]));
                return;
            }}

            // 2. Fallback REST media info endpoint via deterministic shortcode -> mediaId
            var mediaId = shortcodeToMediaId(targetShortcode);
            if (mediaId) {{
                await sleep(220 + Math.floor(Math.random() * 180));
                var restData = await ig.igGet('/api/v1/media/' + encodeURIComponent(mediaId) + '/info/');
                if (restData && Array.isArray(restData.items) && restData.items.length > 0) {{
                    finish(buildResultFromItem(restData.items[0]));
                    return;
                }}
            }}

            finish({{ success: false, error: 'Post item not found via Warm Worker' }});
        }} catch (err) {{
            if (err && err.__secFlag) {{
                finish({{ success: false, security_flag: true, error: String(err.message || 'Instagram security checkpoint') }});
            }} else {{
                finish({{ success: false, error: String(err) }});
            }}
        }}
    }})();
}})({scJson}, {claimJson});";
    }

    private static string BuildInBrowserPostExtractorScript(
        string targetShortcode,
        string[] interceptedPayloads)
    {
        var scJson = JsonSerializer.Serialize(targetShortcode);
        var payloadsJson = JsonSerializer.Serialize(interceptedPayloads ?? []);

        return $@"
(function(targetShortcode, interceptedPayloads) {{
    function finish(obj) {{
        var str = JSON.stringify(obj);
        try {{
            if (window.chrome && window.chrome.webview && window.chrome.webview.postMessage) {{
                window.chrome.webview.postMessage(str);
            }}
        }} catch (e) {{}}
    }}

    function findMediaItem(obj, depth) {{
        if (!obj || depth > 10 || typeof obj !== 'object') return null;
        if (obj.carousel_media && Array.isArray(obj.carousel_media) && obj.carousel_media.length > 0) return obj;
        if (obj.image_versions2 && obj.image_versions2.candidates && obj.image_versions2.candidates.length > 0) return obj;
        if (obj.video_versions && Array.isArray(obj.video_versions) && obj.video_versions.length > 0) return obj;
        if (Array.isArray(obj)) {{
            for (var i = 0; i < obj.length; i++) {{
                var found = findMediaItem(obj[i], depth + 1);
                if (found) return found;
            }}
        }} else {{
            for (var k in obj) {{
                if (obj.hasOwnProperty(k) && typeof obj[k] === 'object') {{
                    var found = findMediaItem(obj[k], depth + 1);
                    if (found) return found;
                }}
            }}
        }}
        return null;
    }}

    function processFoundItem(item) {{
        var isCar = item.carousel_media && Array.isArray(item.carousel_media) && item.carousel_media.length > 1;
        var carItems = [];
        var downloadUrls = [];
        var thumb = '';
        var isVid = Boolean(item.media_type === 2 || (item.video_versions && item.video_versions.length > 0));

        if (isCar) {{
            for (var ci = 0; ci < item.carousel_media.length; ci++) {{
                var sub = item.carousel_media[ci];
                var subIsVid = Boolean(sub.media_type === 2 || (sub.video_versions && sub.video_versions.length > 0));
                var subThumb = (sub.image_versions2 && sub.image_versions2.candidates && sub.image_versions2.candidates.length > 0)
                    ? sub.image_versions2.candidates[0].url : '';
                var subMedia = (subIsVid && sub.video_versions && sub.video_versions.length > 0)
                    ? sub.video_versions[0].url : subThumb;

                if (subMedia) downloadUrls.push(subMedia);
                carItems.push({{
                    index: ci + 1,
                    thumbnail_url: subThumb,
                    media_url: subMedia,
                    is_video: subIsVid,
                    is_selected: true
                }});
            }}
            if (carItems.length > 0) {{
                thumb = carItems[0].thumbnail_url;
            }}
        }} else {{
            if (item.image_versions2 && item.image_versions2.candidates && item.image_versions2.candidates.length > 0) {{
                thumb = item.image_versions2.candidates[0].url;
            }}
            if (isVid && item.video_versions && item.video_versions.length > 0) {{
                downloadUrls.push(item.video_versions[0].url);
            }} else if (thumb) {{
                downloadUrls.push(thumb);
            }}
        }}

        var caption = (item.caption && item.caption.text) ? item.caption.text : '';
        var username = (item.user && item.user.username) ? item.user.username : ((item.owner && item.owner.username) ? item.owner.username : '');
        var author = username ? ('@' + username) : '@instagram';
        var title = caption ? caption.split('\n')[0].substring(0, 120) : ('Instagram - ' + targetShortcode);

        return {{
            success: true,
            shortcode: targetShortcode,
            title: title,
            caption: caption,
            author: author,
            is_video: isVid,
            thumbnail_url: thumb,
            content_type: isCar ? 'Carousel' : (isVid ? 'Reel' : 'Postingan'),
            is_carousel: isCar,
            carousel_items: carItems,
            download_urls: downloadUrls
        }};
    }}

    // 1. Periksa interceptedPayloads terlebih dahulu
    for (var p = 0; p < interceptedPayloads.length; p++) {{
        try {{
            var parsed = JSON.parse(interceptedPayloads[p]);
            var item = findMediaItem(parsed, 0);
            if (item) {{
                var res = processFoundItem(item);
                finish(res);
                return;
            }}
        }} catch (e) {{}}
    }}

    // 2. Periksa skrip tersemat di DOM (script[type=""application/json""][data-sjs])
    var sjs = document.querySelectorAll('script[data-sjs]');
    for (var s = 0; s < sjs.length; s++) {{
        try {{
            var parsedSjs = JSON.parse(sjs[s].textContent || sjs[s].innerText || '');
            var itemSjs = findMediaItem(parsedSjs, 0);
            if (itemSjs) {{
                var resSjs = processFoundItem(itemSjs);
                finish(resSjs);
                return;
            }}
        }} catch (e) {{}}
    }}

    // 3. Fallback: Cari gambar di dalam elemen article / DOM utama
    try {{
        var article = document.querySelector('article') || document.querySelector('main');
        if (article) {{
            var imgs = article.querySelectorAll('img[srcset], ul li img');
            var imgUrls = [];
            for (var im = 0; im < imgs.length; im++) {{
                var src = imgs[im].currentSrc || imgs[im].src;
                if (src && src.indexOf('blob:') !== 0 && src.indexOf('data:') !== 0) {{
                    if (imgUrls.indexOf(src) === -1) imgUrls.push(src);
                }}
            }}
            if (imgUrls.length > 0) {{
                var isDomCar = imgUrls.length > 1;
                var domItems = imgUrls.map(function(u, idx) {{
                    return {{
                        index: idx + 1,
                        thumbnail_url: u,
                        media_url: u,
                        is_video: false,
                        is_selected: true
                    }};
                }});
                finish({{
                    success: true,
                    shortcode: targetShortcode,
                    title: 'Instagram Post - ' + targetShortcode,
                    author: '@instagram',
                    is_video: false,
                    thumbnail_url: imgUrls[0],
                    content_type: isDomCar ? 'Carousel' : 'Postingan',
                    is_carousel: isDomCar,
                    carousel_items: domItems,
                    download_urls: imgUrls
                }});
                return;
            }}
        }}
    }} catch (domEx) {{}}

    finish({{ success: false, error: 'Tidak dapat menemukan data media di halaman Instagram.' }});
}})({scJson}, {payloadsJson});
";
    }

    private static string BuildInBrowserProfileExtractorScript(
        string targetUsername,
        int maxPosts,
        string initialClaim,
        string[] interceptedPayloads)
    {
        var userJson = JsonSerializer.Serialize(targetUsername);
        var claimJson = JsonSerializer.Serialize(initialClaim ?? "0");
        var payloadsJson = JsonSerializer.Serialize(interceptedPayloads ?? []);

        return $@"
(function(targetUsername, maxPosts, initialClaim, interceptedPayloads) {{
    window.__igExtractorDone = false;
    window.__igExtractorResult = null;

    function finish(obj) {{
        var str = JSON.stringify(obj);
        window.__igExtractorResult = str;
        window.__igExtractorDone = true;
        try {{
            if (window.chrome && window.chrome.webview && window.chrome.webview.postMessage) {{
                window.chrome.webview.postMessage(str);
            }}
        }} catch (e) {{}}
    }}

    function sleep(ms) {{
        return new Promise(function(resolve) {{ setTimeout(resolve, ms); }});
    }}

    function getCookieValue(name) {{
        var m = document.cookie.match(new RegExp('(?:^|;\\s*)' + name + '=([^;]*)'));
        return m ? decodeURIComponent(m[1]) : '';
    }}

    function getLsdToken() {{
        try {{
            if (typeof window.require === 'function') {{
                var lMod = window.require('LSD');
                if (lMod && lMod.token) return lMod.token;
            }}
        }} catch (e) {{}}
        try {{
            var inp = document.querySelector('input[name=""lsd""]');
            if (inp && inp.value) return inp.value;
            var html = document.documentElement.innerHTML || '';
            var m = html.match(/""LSD""\s*,\s*\[\]\s*,\s*\{{\s*""token""\s*:\s*""([^""]+)""/);
            if (m && m[1]) return m[1];
            var m2 = html.match(/""lsd""\s*:\s*""([^""]+)""/);
            if (m2 && m2[1]) return m2[1];
        }} catch (e) {{}}
        return 'AVqbxe3J_YA';
    }}

    function getFbDtsg() {{
        try {{
            if (typeof window.require === 'function') {{
                var d1 = window.require('DTSGInitialData');
                if (d1 && d1.token) return d1.token;
                var d2 = window.require('DTSG');
                if (d2 && typeof d2.getToken === 'function') return d2.getToken();
            }}
        }} catch (e) {{}}
        try {{
            var html = document.documentElement.innerHTML || '';
            var m = html.match(/""DTSGInitialData""\s*,\s*\[\]\s*,\s*\{{\s*""token""\s*:\s*""([^""]+)""/);
            if (m && m[1]) return m[1];
            var m2 = html.match(/""fb_dtsg""\s*:\s*""([^""]+)""/);
            if (m2 && m2[1]) return m2[1];
        }} catch (e) {{}}
        return '';
    }}

    function isValidNumericId(val) {{
        if (val === undefined || val === null) return false;
        var s = String(val).trim();
        return s.length > 0 && s !== '0' && /^\d+$/.test(s);
    }}

    function pickBestImageUrl(node) {{
        if (!node) return '';
        if (node.image_versions2 && Array.isArray(node.image_versions2.candidates) && node.image_versions2.candidates.length > 0) {{
            return node.image_versions2.candidates[0].url || '';
        }}
        if (node.display_url) return node.display_url;
        if (Array.isArray(node.display_resources) && node.display_resources.length > 0) {{
            return node.display_resources[node.display_resources.length - 1].src || '';
        }}
        if (node.thumbnail_src) return node.thumbnail_src;
        if (node.thumbnail_url) return node.thumbnail_url;
        return '';
    }}

    function pickBestVideoUrl(node) {{
        if (!node) return '';
        if (Array.isArray(node.video_versions) && node.video_versions.length > 0 && node.video_versions[0].url) {{
            return node.video_versions[0].url;
        }}
        if (node.video_url) return node.video_url;
        if (Array.isArray(node.video_resources) && node.video_resources.length > 0 && node.video_resources[0].src) {{
            return node.video_resources[0].src;
        }}
        return '';
    }}

    (async function() {{
        try {{
            var csrf = getCookieValue('csrftoken');
            var dsUserId = getCookieValue('ds_user_id');
            var debugLogs = [];
            function dlog(msg) {{ debugLogs.push(String(msg)); }}
            var claim = '';
            try {{ claim = window.sessionStorage.getItem('www-claim-v2') || ''; }} catch (e) {{}}
            if (!claim || claim === '0') claim = initialClaim || '0';
            var lsd = getLsdToken();
            var fbDtsg = getFbDtsg();
            dlog('init: url=' + window.location.href + ' dsUserId=' + dsUserId + ' csrfLen=' + (csrf ? csrf.length : 0) + ' claim=' + claim.substring(0, 15) + ' lsd=' + lsd + ' dtsgLen=' + (fbDtsg ? fbDtsg.length : 0) + ' interceptedCount=' + (interceptedPayloads ? interceptedPayloads.length : 0));

            function buildHeaders(isPost, friendlyName) {{
                var h = {{
                    'Accept': '*/*',
                    'X-IG-App-ID': '936619743392459',
                    'X-ASBD-ID': '129477',
                    'X-Requested-With': 'XMLHttpRequest',
                    'X-IG-WWW-Claim': claim || '0'
                }};
                if (csrf) h['X-CSRFToken'] = csrf;
                if (lsd) h['X-FB-LSD'] = lsd;
                if (isPost) h['Content-Type'] = 'application/x-www-form-urlencoded';
                if (friendlyName) h['X-FB-Friendly-Name'] = friendlyName;
                return h;
            }}

            async function igFetchJson(url, options) {{
                try {{
                    var resp = await window.fetch(url, Object.assign({{
                        method: 'GET',
                        credentials: 'include',
                        headers: buildHeaders(false, null)
                    }}, options || {{}}));
                    var newClaim = resp.headers.get('x-ig-set-www-claim');
                    if (newClaim && newClaim.indexOf('hmac.') === 0) {{
                        claim = newClaim;
                        try {{ window.sessionStorage.setItem('www-claim-v2', newClaim); }} catch (e) {{}}
                    }}
                    var text = await resp.text();
                    dlog('fetch ' + url.substring(0, 65) + ' -> status=' + resp.status + ' len=' + (text ? text.length : 0) + ' snip=' + (text ? text.substring(0, 120) : ''));
                    if (resp.status === 401 || resp.status === 403 || resp.status === 429) {{
                        return null;
                    }}
                    if (!text) return null;
                    if (text.indexOf('for (;;);') === 0) text = text.substring(9);
                    return JSON.parse(text);
                }} catch (e) {{
                    dlog('fetch err ' + url.substring(0, 50) + ': ' + String(e));
                    return null;
                }}
            }}

            async function igGraphqlPost(friendlyName, docId, variablesObj) {{
                var bodyParams = new URLSearchParams();
                if (dsUserId) bodyParams.set('av', dsUserId);
                bodyParams.set('__d', 'www');
                bodyParams.set('__user', '0');
                bodyParams.set('__a', '1');
                bodyParams.set('__req', 'b');
                if (fbDtsg) bodyParams.set('fb_dtsg', fbDtsg);
                if (lsd) bodyParams.set('lsd', lsd);
                bodyParams.set('fb_api_caller_class', 'RelayModern');
                bodyParams.set('fb_api_req_friendly_name', friendlyName);
                bodyParams.set('variables', JSON.stringify(variablesObj));
                bodyParams.set('server_timestamps', 'true');
                bodyParams.set('doc_id', String(docId));

                return await igFetchJson('/graphql/query', {{
                    method: 'POST',
                    headers: buildHeaders(true, friendlyName),
                    body: bodyParams.toString()
                }});
            }}

            var userId = '';
            var fullName = targetUsername;
            var biography = '';
            var profilePic = '';
            var followersCount = 0;
            var followingCount = 0;
            var postsCount = 0;
            var isPrivate = false;
            var latestReelMedia = 0;

            var items = [];
            var seenItemIds = {{}};
            var highlightTrayMap = {{}}; // hlId -> {{ id, title, items: [] }}
            var storyNodes = [];
            var nextFeedCursor = '';
            var hasMoreFeed = false;

            function addMediaItem(itemObj) {{
                if (!itemObj || !itemObj.id) return;
                var key = itemObj.category + ':' + itemObj.id;
                var codeKey = itemObj.shortcode ? (itemObj.category + ':' + itemObj.shortcode) : '';
                if (seenItemIds[key] || (codeKey && seenItemIds[codeKey])) return;
                seenItemIds[key] = true;
                if (codeKey) seenItemIds[codeKey] = true;
                items.push(itemObj);
            }}

            function parseFeedNode(rawNode, idxHint) {{
                if (!rawNode || typeof rawNode !== 'object') return;
                var node = rawNode.node || rawNode.media || rawNode;
                if (!node || typeof node !== 'object') return;

                var pk = String(node.pk || node.id || '');
                if (pk.indexOf('_') !== -1) pk = pk.split('_')[0];
                var code = String(node.code || node.shortcode || '');
                if (!pk && !code) return;
                if (!pk) pk = code;
                if (!code) code = pk;

                // Pastikan ini benar-benar node media (punya gambar/video)
                var thumb = pickBestImageUrl(node);
                var vidUrl = pickBestVideoUrl(node);
                var isCarousel = false;
                var carouselUrls = [];

                if (node.edge_sidecar_to_children && Array.isArray(node.edge_sidecar_to_children.edges) && node.edge_sidecar_to_children.edges.length > 0) {{
                    isCarousel = true;
                    for (var c = 0; c < node.edge_sidecar_to_children.edges.length; c++) {{
                        var cNode = node.edge_sidecar_to_children.edges[c].node || node.edge_sidecar_to_children.edges[c];
                        var cVid = pickBestVideoUrl(cNode);
                        var cImg = pickBestImageUrl(cNode);
                        var bestC = cVid || cImg;
                        if (bestC) carouselUrls.push(bestC);
                        if (!thumb && cImg) thumb = cImg;
                    }}
                }} else if (Array.isArray(node.carousel_media) && node.carousel_media.length > 0) {{
                    isCarousel = true;
                    for (var k = 0; k < node.carousel_media.length; k++) {{
                        var sNode = node.carousel_media[k];
                        var sVid = pickBestVideoUrl(sNode);
                        var sImg = pickBestImageUrl(sNode);
                        var bestS = sVid || sImg;
                        if (bestS) carouselUrls.push(bestS);
                        if (!thumb && sImg) thumb = sImg;
                    }}
                }}

                if (!thumb && !vidUrl && carouselUrls.length === 0) return;

                var isVid = Boolean(
                    node.is_video ||
                    node.media_type === 2 ||
                    node.product_type === 'clips' ||
                    node.__typename === 'GraphVideo' ||
                    node.__typename === 'XDTGraphVideo' ||
                    vidUrl
                );

                var mediaUrl = isVid ? (vidUrl || thumb) : (thumb || vidUrl);
                if (!isCarousel && mediaUrl) {{
                    carouselUrls = [mediaUrl];
                }}

                var cap = '';
                if (node.caption && typeof node.caption === 'object' && node.caption.text) {{
                    cap = node.caption.text;
                }} else if (typeof node.caption === 'string') {{
                    cap = node.caption;
                }} else if (node.edge_media_to_caption && Array.isArray(node.edge_media_to_caption.edges) && node.edge_media_to_caption.edges.length > 0) {{
                    cap = (node.edge_media_to_caption.edges[0].node && node.edge_media_to_caption.edges[0].node.text) || '';
                }}

                var title = cap ? cap.split('\n')[0].substring(0, 80) : ('Post ' + (idxHint || (items.length + 1)));
                var ts = node.taken_at_timestamp || node.taken_at || node.created_at;
                var dateStr = ts ? new Date(Number(ts) * 1000).toISOString() : null;

                if (node.user && typeof node.user === 'object') {{
                    if (!isValidNumericId(userId) && isValidNumericId(node.user.pk || node.user.id)) {{
                        userId = String(node.user.pk || node.user.id);
                    }}
                    if (!profilePic) {{
                        profilePic = (node.user.hd_profile_pic_url_info && node.user.hd_profile_pic_url_info.url) || node.user.profile_pic_url || '';
                    }}
                    if (node.user.full_name && fullName === targetUsername) {{
                        fullName = node.user.full_name;
                    }}
                }}

                addMediaItem({{
                    id: pk,
                    shortcode: code,
                    title: title,
                    thumbnail_url: thumb || mediaUrl,
                    media_url: mediaUrl,
                    category: isVid ? 'Reels' : 'Foto',
                    is_video: isVid,
                    is_carousel: isCarousel,
                    carousel_count: carouselUrls.length || 1,
                    carousel_urls: carouselUrls,
                    date: dateStr
                }});
            }}

            function parseStoryOrHighlightItem(sNode, category, albumTitle, albumId, idx) {{
                if (!sNode || typeof sNode !== 'object') return;
                var item = sNode.node || sNode;
                var sid = String(item.pk || item.id || '');
                if (sid.indexOf('_') !== -1) sid = sid.split('_')[0];
                if (!sid) sid = category.toLowerCase() + '_' + idx;
                var scode = String(item.code || item.shortcode || sid);

                var thumb = pickBestImageUrl(item);
                var vidUrl = pickBestVideoUrl(item);
                if (!thumb && !vidUrl) return;

                var isVid = Boolean(
                    item.media_type === 2 ||
                    item.is_video ||
                    item.__typename === 'GraphVideo' ||
                    item.__typename === 'XDTGraphVideo' ||
                    vidUrl
                );
                var mediaUrl = isVid ? (vidUrl || thumb) : (thumb || vidUrl);
                var ts = item.taken_at || item.taken_at_timestamp;
                var dateStr = ts ? new Date(Number(ts) * 1000).toISOString() : null;

                var title = category === 'Story'
                    ? ('Story ' + idx)
                    : ((albumTitle || 'Highlight') + ' #' + idx);

                addMediaItem({{
                    id: sid,
                    shortcode: scode,
                    title: title,
                    thumbnail_url: thumb || mediaUrl,
                    media_url: mediaUrl,
                    category: category,
                    is_video: isVid,
                    is_carousel: false,
                    carousel_count: 1,
                    carousel_urls: [mediaUrl],
                    date: dateStr,
                    album_title: albumTitle || null,
                    album_id: albumId || null
                }});
            }}

            function registerHighlightNode(hObj) {{
                if (!hObj || typeof hObj !== 'object') return;
                var hNode = hObj.node || hObj;
                var rawId = String(hNode.id || hNode.pk || '');
                if (!rawId) return;
                var hlId = rawId.indexOf('highlight:') === 0 ? rawId : ('highlight:' + rawId);
                var hTitle = hNode.title || 'Highlight';
                if (!highlightTrayMap[hlId]) {{
                    highlightTrayMap[hlId] = {{
                        id: hlId,
                        title: hTitle,
                        items: []
                    }};
                }} else if (hNode.title && highlightTrayMap[hlId].title === 'Highlight') {{
                    highlightTrayMap[hlId].title = hNode.title;
                }}
                if (Array.isArray(hNode.items) && hNode.items.length > 0) {{
                    highlightTrayMap[hlId].items = hNode.items;
                }}
            }}

            function inspectObjectTree(root) {{
                var visited = new Set();
                function walk(obj, depth) {{
                    if (!obj || typeof obj !== 'object' || depth > 18) return;
                    if (visited.has(obj)) return;
                    visited.add(obj);

                    if (Array.isArray(obj)) {{
                        for (var i = 0; i < obj.length; i++) walk(obj[i], depth + 1);
                        return;
                    }}

                    // 1. Deteksi objek User Profil
                    if (obj.username && String(obj.username).toLowerCase() === targetUsername.toLowerCase()) {{
                        if (!isValidNumericId(userId) && isValidNumericId(obj.id || obj.pk)) {{
                            userId = String(obj.id || obj.pk);
                        }}
                        if (obj.full_name) fullName = obj.full_name;
                        if (obj.biography !== undefined && obj.biography !== null && !biography) biography = obj.biography;
                        var pic = (obj.hd_profile_pic_url_info && obj.hd_profile_pic_url_info.url) || obj.profile_pic_url_hd || obj.profile_pic_url;
                        if (pic) profilePic = pic;
                        if (obj.edge_followed_by && typeof obj.edge_followed_by.count === 'number') followersCount = obj.edge_followed_by.count;
                        else if (typeof obj.follower_count === 'number' && obj.follower_count > 0) followersCount = obj.follower_count;

                        if (obj.edge_follow && typeof obj.edge_follow.count === 'number') followingCount = obj.edge_follow.count;
                        else if (typeof obj.following_count === 'number' && obj.following_count > 0) followingCount = obj.following_count;

                        if (obj.edge_owner_to_timeline_media && typeof obj.edge_owner_to_timeline_media.count === 'number') postsCount = obj.edge_owner_to_timeline_media.count;
                        else if (typeof obj.media_count === 'number' && obj.media_count > 0) postsCount = obj.media_count;

                        if (obj.is_private !== undefined) isPrivate = Boolean(obj.is_private);
                        if (typeof obj.latest_reel_media === 'number' && obj.latest_reel_media > 0) latestReelMedia = obj.latest_reel_media;
                    }}

                    // 2. Deteksi koneksi Timeline / Feed GraphQL
                    if (obj.xdt_api__v1__feed__user_timeline_graphql_connection && Array.isArray(obj.xdt_api__v1__feed__user_timeline_graphql_connection.edges)) {{
                        var conn1 = obj.xdt_api__v1__feed__user_timeline_graphql_connection;
                        var edges1 = conn1.edges;
                        for (var e1 = 0; e1 < edges1.length; e1++) parseFeedNode(edges1[e1], e1 + 1);
                        if (conn1.page_info && conn1.page_info.end_cursor && !nextFeedCursor) {{
                            nextFeedCursor = String(conn1.page_info.end_cursor);
                            hasMoreFeed = Boolean(conn1.page_info.has_next_page);
                        }}
                    }}
                    if (obj.edge_owner_to_timeline_media && Array.isArray(obj.edge_owner_to_timeline_media.edges)) {{
                        var conn2 = obj.edge_owner_to_timeline_media;
                        var edges2 = conn2.edges;
                        for (var e2 = 0; e2 < edges2.length; e2++) parseFeedNode(edges2[e2], e2 + 1);
                        if (conn2.page_info && conn2.page_info.end_cursor && !nextFeedCursor) {{
                            nextFeedCursor = String(conn2.page_info.end_cursor);
                            hasMoreFeed = Boolean(conn2.page_info.has_next_page);
                        }}
                    }}

                    // 3. Deteksi Tray Highlight
                    if (obj.xdt_api__v1__highlights__profile_tray) {{
                        var pt = obj.xdt_api__v1__highlights__profile_tray;
                        if (Array.isArray(pt.tray)) {{
                            for (var t1 = 0; t1 < pt.tray.length; t1++) registerHighlightNode(pt.tray[t1]);
                        }}
                        if (Array.isArray(pt.edges)) {{
                            for (var t2 = 0; t2 < pt.edges.length; t2++) registerHighlightNode(pt.edges[t2]);
                        }}
                    }}
                    if (obj.highlights && Array.isArray(obj.highlights.edges)) {{
                        for (var h1 = 0; h1 < obj.highlights.edges.length; h1++) registerHighlightNode(obj.highlights.edges[h1]);
                    }}
                    if (obj.edge_highlight_reels && Array.isArray(obj.edge_highlight_reels.edges)) {{
                        for (var h2 = 0; h2 < obj.edge_highlight_reels.edges.length; h2++) registerHighlightNode(obj.edge_highlight_reels.edges[h2]);
                    }}
                    if (Array.isArray(obj.tray) && obj.tray.length > 0 && obj.tray[0] && (String(obj.tray[0].id || '').indexOf('highlight:') === 0 || obj.tray[0].reel_type === 'highlight_reel')) {{
                        for (var h3 = 0; h3 < obj.tray.length; h3++) registerHighlightNode(obj.tray[h3]);
                    }}
                    if ((typeof obj.id === 'string' && obj.id.indexOf('highlight:') === 0) || obj.reel_type === 'highlight_reel') {{
                        registerHighlightNode(obj);
                    }}

                    // 4. Deteksi Reels Media (Story / Highlight Reels)
                    if (Array.isArray(obj.reels_media)) {{
                        for (var rm = 0; rm < obj.reels_media.length; rm++) {{
                            var rObj = obj.reels_media[rm];
                            if (!rObj) continue;
                            var rId = String(rObj.id || rObj.pk || '');
                            if (rId.indexOf('highlight:') === 0 || rObj.reel_type === 'highlight_reel') {{
                                registerHighlightNode(rObj);
                            }} else if (Array.isArray(rObj.items) && (!userId || rId === String(userId))) {{
                                for (var si = 0; si < rObj.items.length; si++) storyNodes.push(rObj.items[si]);
                            }}
                        }}
                    }}

                    var keys = Object.keys(obj);
                    for (var k = 0; k < keys.length; k++) {{
                        var key = keys[k];
                        if (key === 'extensions' || key === 'require' || key === 'define') continue;
                        walk(obj[key], depth + 1);
                    }}
                }}
                walk(root, 0);
            }}

            // LANGKAH 1: Periksa semua payload yang sudah terintersep secara pasif oleh WebView2
            if (Array.isArray(interceptedPayloads)) {{
                for (var p = 0; p < interceptedPayloads.length; p++) {{
                    try {{
                        var rawText = interceptedPayloads[p];
                        if (!rawText) continue;
                        if (rawText.indexOf('for (;;);') === 0) rawText = rawText.substring(9);
                        var parsed = JSON.parse(rawText);
                        inspectObjectTree(parsed);
                    }} catch (e) {{}}
                }}
            }}

            // LANGKAH 2: Periksa semua <script type=""application/json""> yang di-embed SSR Polaris di DOM
            try {{
                var sjsScripts = document.querySelectorAll('script[type=""application/json""]');
                for (var s = 0; s < sjsScripts.length; s++) {{
                    var sText = sjsScripts[s].textContent || '';
                    if (sText.length > 30 && (
                        sText.indexOf(targetUsername) !== -1 ||
                        sText.indexOf('highlight:') !== -1 ||
                        sText.indexOf('user_timeline_graphql_connection') !== -1 ||
                        sText.indexOf('edge_owner_to_timeline_media') !== -1 ||
                        sText.indexOf('highlights') !== -1
                    )) {{
                        try {{
                            inspectObjectTree(JSON.parse(sText));
                        }} catch (e) {{}}
                    }}
                }}
            }} catch (e) {{}}

            // LANGKAH 3: Pindai state React Fiber pada elemen DOM (untuk Highlight & User ID yang sudah dirender React)
            try {{
                var domEls = document.querySelectorAll('header, main, ul, a[href*=""/stories/""]');
                for (var d = 0; d < domEls.length; d++) {{
                    var el = domEls[d];
                    var elKeys = Object.keys(el);
                    for (var ek = 0; ek < elKeys.length; ek++) {{
                        if (elKeys[ek].indexOf('__reactProps$') === 0 || elKeys[ek].indexOf('__reactFiber$') === 0) {{
                            try {{ inspectObjectTree(el[elKeys[ek]]); }} catch (e) {{}}
                        }}
                    }}
                }}
            }} catch (e) {{}}

            // LANGKAH 4: Jika profil atau userId belum lengkap, panggil web_profile_info langsung dari dalam browser
            var currentFeedCount = items.filter(function(i) {{ return i.category === 'Foto' || i.category === 'Reels'; }}).length;
            if (!isValidNumericId(userId) || followersCount === 0 || currentFeedCount === 0) {{
                var wpData = await igFetchJson('/api/v1/users/web_profile_info/?username=' + encodeURIComponent(targetUsername));
                if (wpData) {{
                    inspectObjectTree(wpData);
                }}
            }}

            // Fallback ekstraksi userId dari HTML jika masih kosong
            if (!isValidNumericId(userId)) {{
                var htmlContent = document.documentElement.innerHTML || '';
                var idMatch = htmlContent.match(/""profilePage_(\d+)""/) ||
                              htmlContent.match(/""target_id""\s*:\s*""(\d+)""/) ||
                              htmlContent.match(/""user_id""\s*:\s*""(\d+)""/);
                if (idMatch && isValidNumericId(idMatch[1])) {{
                    userId = idMatch[1];
                }}
            }}

            // Fallback ekstraksi postsCount & followersCount dari meta description / header DOM jika masih 0
            try {{
                if (postsCount === 0 || followersCount === 0) {{
                    var metaDesc = (document.querySelector('meta[name=""description""]') || {{}}).content || '';
                    var parseCompact = function(numStr) {{
                        if (!numStr) return 0;
                        var s = String(numStr).trim().replace(/,/g, '');
                        var mult = 1;
                        if (/k$/i.test(s)) {{ mult = 1000; s = s.slice(0, -1); }}
                        else if (/m$/i.test(s)) {{ mult = 1000000; s = s.slice(0, -1); }}
                        var n = parseFloat(s);
                        return isNaN(n) ? 0 : Math.round(n * mult);
                    }};
                    if (followersCount === 0) {{
                        var mf = metaDesc.match(/([\d,.]+[KMkm]?)\s+Followers/i);
                        if (mf) followersCount = parseCompact(mf[1]);
                    }}
                    if (postsCount === 0) {{
                        var mp = metaDesc.match(/([\d,.]+[KMkm]?)\s+Posts/i);
                        if (mp) postsCount = parseCompact(mp[1]);
                    }}
                    if (postsCount === 0 || followersCount === 0) {{
                        var hdrText = (document.querySelector('header') || {{}}).innerText || '';
                        if (postsCount === 0) {{
                            var hp = hdrText.match(/([\d,.]+[KMkm]?)\s+(?:posts?|postingan)/i);
                            if (hp) postsCount = parseCompact(hp[1]);
                        }}
                        if (followersCount === 0) {{
                            var hf = hdrText.match(/([\d,.]+[KMkm]?)\s+(?:followers?|pengikut)/i);
                            if (hf) followersCount = parseCompact(hf[1]);
                        }}
                    }}
                }}
            }} catch (e) {{}}

            // LANGKAH 5: Ekstraksi & Pagination Feed via GraphQL Relay 2026 (PolarisProfilePostsQuery / PolarisProfilePostsTabContentQuery_connection) + REST Fallback
            async function fetchGqlFeedPage(cursorVal) {{
                var docEntries = !cursorVal
                    ? [
                        {{ name: 'PolarisProfilePostsQuery', id: '29156678094015645' }},
                        {{ name: 'PolarisProfilePostsTabContentQuery_connection', id: '28544666141895803' }},
                        {{ name: 'PolarisProfilePostsQuery', id: '29658130283778926' }}
                      ]
                    : [
                        {{ name: 'PolarisProfilePostsTabContentQuery_connection', id: '28544666141895803' }},
                        {{ name: 'PolarisProfilePostsQuery', id: '29156678094015645' }},
                        {{ name: 'PolarisProfilePostsQuery', id: '29658130283778926' }}
                      ];

                for (var dIdx = 0; dIdx < docEntries.length; dIdx++) {{
                    var entry = docEntries[dIdx];
                    var vars = {{
                        data: {{
                            count: 12,
                            include_reel_media_seen_timestamp: true,
                            include_relationship_info: true,
                            latest_besties_reel_media: true,
                            latest_reel_media: true
                        }},
                        username: targetUsername,
                        __relay_internal__pv__PolarisMultiCaptionCarouselEnabledrelayprovider: false,
                        __relay_internal__pv__PolarisShortDramaEnabledrelayprovider: false,
                        __relay_internal__pv__PolarisSEOIsCrawlerrelayprovider: false,
                        __relay_internal__pv__PolarisThreadsStyleCommentsEnabledrelayprovider: false,
                        __relay_internal__pv__PolarisReelsRecoDebugOverlayEnabledrelayprovider: false,
                        __relay_internal__pv__PolarisIsLoggedInrelayprovider: true,
                        __relay_internal__pv__PolarisShareSheetV3relayprovider: true
                    }};
                    if (cursorVal || entry.id === '28544666141895803') {{
                        vars.after = cursorVal || null;
                        vars.before = null;
                        vars.first = 12;
                        vars.last = null;
                        vars.include_multi_captions = false;
                    }}

                    var gqlRes = await igGraphqlPost(entry.name, entry.id, vars);
                    if (gqlRes && gqlRes.data) {{
                        var conn = gqlRes.data.xdt_api__v1__feed__user_timeline_graphql_connection ||
                                   (gqlRes.data.user ? (gqlRes.data.user.edge_owner_to_timeline_media || gqlRes.data.user.timeline) : null);
                        if (conn && Array.isArray(conn.edges) && conn.edges.length > 0) {{
                            for (var ge = 0; ge < conn.edges.length; ge++) {{
                                parseFeedNode(conn.edges[ge], items.length + 1);
                            }}
                            var pi = conn.page_info || {{}};
                            return {{
                                ok: true,
                                endCursor: pi.end_cursor ? String(pi.end_cursor) : '',
                                hasNext: Boolean(pi.has_next_page && pi.end_cursor)
                            }};
                        }}
                    }}
                }}
                return {{ ok: false, endCursor: '', hasNext: false }};
            }}

            currentFeedCount = items.filter(function(i) {{ return i.category === 'Foto' || i.category === 'Reels'; }}).length;
            var targetInitialFeed = Math.min(maxPosts || 24, 24);
            var needMoreInitial = currentFeedCount < targetInitialFeed && (postsCount === 0 || currentFeedCount < postsCount);
            if (needMoreInitial || !nextFeedCursor) {{
                // Jika cursor SSR diawali 'AQ' atau belum ada, mulai dari halaman 1 GraphQL agar mendapat cursor Relay asli
                var gqlCursor = (nextFeedCursor && nextFeedCursor.indexOf('AQ') !== 0 && nextFeedCursor.indexOf('_') !== -1)
                    ? nextFeedCursor
                    : '';
                var gqlPages = 0;
                var prevGqlCursor = '';
                var gqlWorked = false;

                while (gqlPages < 2) {{
                    gqlPages++;
                    if (gqlPages > 1) await sleep(60);
                    var pageRes = await fetchGqlFeedPage(gqlCursor || null);
                    if (!pageRes.ok) break;
                    gqlWorked = true;
                    nextFeedCursor = pageRes.endCursor;
                    hasMoreFeed = pageRes.hasNext;
                    currentFeedCount = items.filter(function(i) {{ return i.category === 'Foto' || i.category === 'Reels'; }}).length;
                    if (!hasMoreFeed || !nextFeedCursor || nextFeedCursor === prevGqlCursor || currentFeedCount >= targetInitialFeed) {{
                        break;
                    }}
                    prevGqlCursor = nextFeedCursor;
                    gqlCursor = nextFeedCursor;
                }}

                // Fallback REST jika GraphQL tidak mengembalikan hasil
                if (!gqlWorked && currentFeedCount < targetInitialFeed) {{
                    var restFeedRes = null;
                    if (isValidNumericId(userId)) {{
                        restFeedRes = await igFetchJson('/api/v1/feed/user/' + encodeURIComponent(userId) + '/?count=33');
                    }}
                    if (!restFeedRes || !Array.isArray(restFeedRes.items) || restFeedRes.items.length === 0) {{
                        restFeedRes = await igFetchJson('/api/v1/feed/user/' + encodeURIComponent(targetUsername) + '/username/?count=33');
                    }}
                    if (restFeedRes && Array.isArray(restFeedRes.items) && restFeedRes.items.length > 0) {{
                        for (var fi = 0; fi < restFeedRes.items.length; fi++) {{
                            parseFeedNode(restFeedRes.items[fi], fi + 1);
                        }}
                        if (restFeedRes.next_max_id) {{
                            nextFeedCursor = String(restFeedRes.next_max_id);
                            hasMoreFeed = Boolean(restFeedRes.more_available);
                        }} else {{
                            hasMoreFeed = false;
                            nextFeedCursor = '';
                        }}
                    }}
                }}
            }}

            // LANGKAH 6 & 7: Jalankan STORY AKTIF + HIGHLIGHT TRAY secara paralel (tanpa memblokir render awal dengan ratusan album Highlight)
            var pendingHlIds = [];
            var highlightTitlesMap = {{}};
            if (isValidNumericId(userId)) {{
                var needHlTray = Object.keys(highlightTrayMap).length === 0;
                var storyPromise = igGraphqlPost('PolarisStoriesV3ReelPageStandaloneQuery', '28449850404637481', {{
                    is_highlight: false,
                    media_id: null,
                    reel_ids_arr: [String(userId)],
                    __relay_internal__pv__PolarisCommunityNoteStoriesLabelEnabledrelayprovider: false
                }});
                var hlTrayPromise = needHlTray
                    ? igGraphqlPost('PolarisProfileStoryHighlightsTrayContentQuery', '26970053832668570', {{
                        user_id: String(userId)
                    }})
                    : Promise.resolve(null);

                var parallelResults = await Promise.all([storyPromise, hlTrayPromise]);
                var gqlStory = parallelResults[0];
                var gqlHlTray = parallelResults[1];

                if (gqlStory && gqlStory.data) {{
                    var stConn = gqlStory.data.xdt_api__v1__feed__reels_media || gqlStory.data;
                    var stArr = stConn.reels_media || [];
                    if (stArr.length > 0 && Array.isArray(stArr[0].items)) {{
                        for (var s1 = 0; s1 < stArr[0].items.length; s1++) {{
                            storyNodes.push(stArr[0].items[s1]);
                        }}
                    }}
                }}

                if (storyNodes.length === 0 && latestReelMedia > 0) {{
                    var qhVars = JSON.stringify({{
                        reel_ids: [String(userId)],
                        tag_names: [],
                        location_ids: [],
                        highlight_reel_ids: [],
                        precomposed_overlay: false
                    }});
                    var qhStory = await igFetchJson('/graphql/query/?query_hash=303a4ae99711322310f25250d988f3b7&variables=' + encodeURIComponent(qhVars));
                    if (qhStory && qhStory.data && Array.isArray(qhStory.data.reels_media) && qhStory.data.reels_media.length > 0) {{
                        var qhItems = qhStory.data.reels_media[0].items || [];
                        for (var s2 = 0; s2 < qhItems.length; s2++) {{
                            storyNodes.push(qhItems[s2]);
                        }}
                    }}
                }}

                for (var sn = 0; sn < storyNodes.length; sn++) {{
                    parseStoryOrHighlightItem(storyNodes[sn], 'Story', null, null, sn + 1);
                }}

                if (gqlHlTray) {{
                    inspectObjectTree(gqlHlTray);
                }}

                var hlKeys = Object.keys(highlightTrayMap);
                dlog('Highlights tray discovered: ' + hlKeys.length + ' albums (deferred to background)');
                for (var hk = 0; hk < hlKeys.length && hk < 60; hk++) {{
                    var entry = highlightTrayMap[hlKeys[hk]];
                    if (entry && entry.id) {{
                        highlightTitlesMap[entry.id] = entry.title || 'Highlight';
                        if (Array.isArray(entry.items) && entry.items.length > 0) {{
                            for (var hi = 0; hi < entry.items.length; hi++) {{
                                parseStoryOrHighlightItem(entry.items[hi], 'Highlight', entry.title, entry.id, hi + 1);
                            }}
                        }} else {{
                            pendingHlIds.push(entry.id);
                        }}
                    }}
                }}
            }}

            // LANGKAH 8: Fallback DOM terakhir jika feed masih 0 tetapi ada elemen post di layar
            currentFeedCount = items.filter(function(i) {{ return i.category === 'Foto' || i.category === 'Reels'; }}).length;
            if (currentFeedCount === 0) {{
                var domLinks = Array.from(document.querySelectorAll('a[href*=""/p/""], a[href*=""/reel/""]'));
                for (var dl = 0; dl < domLinks.length; dl++) {{
                    var aEl = domLinks[dl];
                    var href = aEl.getAttribute('href') || '';
                    var mCode = href.match(/\/(?:p|reel|reels)\/([^/?#]+)/);
                    if (!mCode) continue;
                    var sc = mCode[1];
                    var imgEl = aEl.querySelector('img');
                    var imgSrc = imgEl ? (imgEl.currentSrc || imgEl.src || '') : '';
                    if (!imgSrc) imgSrc = 'https://www.instagram.com/p/' + sc + '/media/?size=l';
                    var altTxt = imgEl ? (imgEl.alt || '') : '';
                    var isReelLink = href.indexOf('/reel/') !== -1 || href.indexOf('/reels/') !== -1;
                    addMediaItem({{
                        id: sc,
                        shortcode: sc,
                        title: altTxt ? altTxt.split('\n')[0].substring(0, 80) : ('Post ' + (dl + 1)),
                        thumbnail_url: imgSrc,
                        media_url: imgSrc,
                        category: isReelLink ? 'Reels' : 'Foto',
                        is_video: isReelLink,
                        is_carousel: false,
                        carousel_count: 1,
                        carousel_urls: [imgSrc],
                        date: null
                    }});
                }}
            }}

            if (postsCount === 0) {{
                postsCount = items.filter(function(i) {{ return i.category === 'Foto' || i.category === 'Reels'; }}).length;
            }}

            dlog('final: userId=' + userId + ' items=' + items.length + ' hlTrayKeys=' + Object.keys(highlightTrayMap).join(',') + ' stories=' + storyNodes.length);

            finish({{
                success: true,
                debug_logs: debugLogs,
                profile: {{
                    username: '@' + targetUsername,
                    user_id: userId || '',
                    full_name: fullName || targetUsername,
                    biography: biography || '',
                    profile_pic_url: profilePic || '',
                    followers_count: followersCount,
                    following_count: followingCount,
                    posts_count: postsCount,
                    is_private: isPrivate,
                    has_session: true,
                    next_cursor: nextFeedCursor || '',
                    has_more: Boolean(hasMoreFeed && nextFeedCursor),
                    pending_highlight_ids: pendingHlIds,
                    highlight_titles: highlightTitlesMap,
                    items: items
                }},
                items: items
            }});
        }} catch (err) {{
            finish({{
                success: false,
                debug_logs: typeof debugLogs !== 'undefined' ? debugLogs : [],
                error: String((err && err.message) || err || 'In-browser JS error')
            }});
        }}
    }})();
}})({userJson}, {maxPosts}, {claimJson}, {payloadsJson});
";
    }

    public static async Task<string?> LoadMoreProfileFeedInBrowserAsync(
        string urlOrUsername,
        string? userId,
        string nextCursor,
        int count = 33,
        CancellationToken ct = default)
    {
        if (_isInteractiveLoginActive || !Directory.Exists(WebViewProfileDirectory) || string.IsNullOrWhiteSpace(nextCursor))
            return null;

        var cleanUser = urlOrUsername.Trim().TrimStart('@').Trim('/');
        if (cleanUser.Contains("instagram.com", StringComparison.OrdinalIgnoreCase))
        {
            var m = System.Text.RegularExpressions.Regex.Match(cleanUser, @"instagram\.com/([^/?#]+)");
            if (m.Success) cleanUser = m.Groups[1].Value;
        }
        if (string.IsNullOrWhiteSpace(cleanUser))
            return null;

        var userJson = JsonSerializer.Serialize(cleanUser);
        var uidJson = JsonSerializer.Serialize(userId ?? string.Empty);
        var cursorJson = JsonSerializer.Serialize(nextCursor);
        var claimJson = JsonSerializer.Serialize(GetSavedWwwClaim());
        var prelude = BuildWarmWorkerJsPrelude();
        var jsScript = $@"
(function(targetUsername, targetUserId, cursor, batchCount, initialClaim) {{
{prelude}
    function parseNode(rawNode, idxHint) {{
        var node = rawNode && (rawNode.node || rawNode.media || rawNode);
        if (!node || typeof node !== 'object') return null;
        var pk = String(node.pk || node.id || '');
        if (pk.indexOf('_') !== -1) pk = pk.split('_')[0];
        var code = String(node.code || node.shortcode || '');
        if (!pk && !code) return null;
        var thumb = pickImg(node);
        var vidUrl = pickVid(node);
        var isCarousel = false;
        var carouselUrls = [];
        if (node.edge_sidecar_to_children && Array.isArray(node.edge_sidecar_to_children.edges) && node.edge_sidecar_to_children.edges.length > 0) {{
            isCarousel = true;
            for (var c = 0; c < node.edge_sidecar_to_children.edges.length; c++) {{
                var cn = node.edge_sidecar_to_children.edges[c].node || node.edge_sidecar_to_children.edges[c];
                var bestC = pickVid(cn) || pickImg(cn);
                if (bestC) carouselUrls.push(bestC);
                if (!thumb) thumb = pickImg(cn);
            }}
        }} else if (Array.isArray(node.carousel_media) && node.carousel_media.length > 0) {{
            isCarousel = true;
            for (var k = 0; k < node.carousel_media.length; k++) {{
                var sn = node.carousel_media[k];
                var bestS = pickVid(sn) || pickImg(sn);
                if (bestS) carouselUrls.push(bestS);
                if (!thumb) thumb = pickImg(sn);
            }}
        }}
        if (!thumb && !vidUrl && carouselUrls.length === 0) return null;
        var isVid = Boolean(node.is_video || node.media_type === 2 || node.product_type === 'clips' || node.__typename === 'GraphVideo' || node.__typename === 'XDTGraphVideo' || vidUrl);
        var mediaUrl = isVid ? (vidUrl || thumb) : (thumb || vidUrl);
        if (!isCarousel && mediaUrl) carouselUrls = [mediaUrl];
        var cap = '';
        if (node.caption && typeof node.caption === 'object' && node.caption.text) cap = node.caption.text;
        else if (typeof node.caption === 'string') cap = node.caption;
        else if (node.edge_media_to_caption && Array.isArray(node.edge_media_to_caption.edges) && node.edge_media_to_caption.edges.length > 0) {{
            cap = (node.edge_media_to_caption.edges[0].node && node.edge_media_to_caption.edges[0].node.text) || '';
        }}
        var ts = node.taken_at_timestamp || node.taken_at || node.created_at;
        return {{
            id: pk || code,
            shortcode: code || pk,
            title: cap ? cap.split('\n')[0].substring(0, 80) : ('Post ' + idxHint),
            thumbnail_url: thumb || mediaUrl,
            media_url: mediaUrl,
            category: isVid ? 'Reels' : 'Foto',
            is_video: isVid,
            is_carousel: isCarousel && carouselUrls.length > 1,
            carousel_count: carouselUrls.length > 0 ? carouselUrls.length : 1,
            carousel_urls: carouselUrls,
            date: ts ? new Date(Number(ts) * 1000).toISOString() : null
        }};
    }}
    (async function() {{
        try {{
            var ig = createIgClient(initialClaim);
            var items = [];
            var seenIds = {{}};
            var curCursor = cursor;
            var newCursor = '';
            var hasMore = false;

            // 1. Primary GraphQL Relay pagination (safe 2 pages / ~24 posts per batch with human jitter)
            var docEntries = [
                {{ name: 'PolarisProfilePostsTabContentQuery_connection', id: IG_DOC_IDS.profilePostsConn }},
                {{ name: 'PolarisProfilePostsQuery', id: IG_DOC_IDS.profilePosts }},
                {{ name: 'PolarisProfilePostsQuery', id: IG_DOC_IDS.profilePostsFallback }}
            ];
            var gqlWorked = false;
            for (var page = 0; page < 2 && curCursor; page++) {{
                if (page > 0) await sleep(550 + Math.floor(Math.random() * 400));
                var pageLoaded = false;
                for (var di = 0; di < docEntries.length; di++) {{
                    var entry = docEntries[di];
                    var vars = {{
                        after: curCursor,
                        before: null,
                        data: {{
                            count: 12,
                            include_reel_media_seen_timestamp: true,
                            include_relationship_info: true,
                            latest_besties_reel_media: true,
                            latest_reel_media: true
                        }},
                        first: 12,
                        last: null,
                        include_multi_captions: false,
                        username: targetUsername,
                        __relay_internal__pv__PolarisMultiCaptionCarouselEnabledrelayprovider: false,
                        __relay_internal__pv__PolarisShortDramaEnabledrelayprovider: false,
                        __relay_internal__pv__PolarisSEOIsCrawlerrelayprovider: false,
                        __relay_internal__pv__PolarisThreadsStyleCommentsEnabledrelayprovider: false,
                        __relay_internal__pv__PolarisReelsRecoDebugOverlayEnabledrelayprovider: false,
                        __relay_internal__pv__PolarisIsLoggedInrelayprovider: true,
                        __relay_internal__pv__PolarisShareSheetV3relayprovider: true
                    }};
                    var gData = await ig.igGql(entry.name, entry.id, vars);
                    var conn = gData && gData.data && (gData.data.xdt_api__v1__feed__user_timeline_graphql_connection ||
                               (gData.data.user ? (gData.data.user.edge_owner_to_timeline_media || gData.data.user.timeline) : null));
                    if (conn && Array.isArray(conn.edges) && conn.edges.length > 0) {{
                        for (var ge = 0; ge < conn.edges.length; ge++) {{
                            var parsedG = parseNode(conn.edges[ge], items.length + 1);
                            if (parsedG && !seenIds[parsedG.id]) {{
                                seenIds[parsedG.id] = true;
                                items.push(parsedG);
                            }}
                        }}
                        var pi = conn.page_info || {{}};
                        newCursor = pi.end_cursor ? String(pi.end_cursor) : '';
                        hasMore = Boolean(pi.has_next_page && newCursor && newCursor !== curCursor);
                        curCursor = hasMore ? newCursor : '';
                        gqlWorked = true;
                        pageLoaded = true;
                        break;
                    }}
                }}
                if (!pageLoaded || !hasMore) break;
            }}

            // 2. Secondary REST feed pagination fallback
            if (!gqlWorked) {{
                var urls = [];
                if (targetUserId && /^\d+$/.test(targetUserId)) {{
                    urls.push('/api/v1/feed/user/' + encodeURIComponent(targetUserId) + '/?count=' + batchCount + '&max_id=' + encodeURIComponent(cursor));
                }}
                urls.push('/api/v1/feed/user/' + encodeURIComponent(targetUsername) + '/username/?count=' + batchCount + '&max_id=' + encodeURIComponent(cursor));

                for (var ui = 0; ui < urls.length; ui++) {{
                    var data = await ig.igGet(urls[ui]);
                    if (data && Array.isArray(data.items) && data.items.length > 0) {{
                        for (var i = 0; i < data.items.length; i++) {{
                            var parsed = parseNode(data.items[i], i + 1);
                            if (parsed && !seenIds[parsed.id]) {{
                                seenIds[parsed.id] = true;
                                items.push(parsed);
                            }}
                        }}
                        newCursor = data.next_max_id ? String(data.next_max_id) : '';
                        hasMore = Boolean(data.more_available && newCursor && newCursor !== cursor);
                        break;
                    }}
                }}
            }}

            finish({{
                success: true,
                items: items,
                next_cursor: newCursor,
                has_more: hasMore
            }});
        }} catch (err) {{
            if (err && err.__secFlag) {{
                finish({{ success: false, security_flag: true, error: String(err.message || 'Instagram security checkpoint') }});
            }} else {{
                finish({{
                    success: false,
                    error: String((err && err.message) || err || 'Load more failed')
                }});
            }}
        }}
    }})();
}})({userJson}, {uidJson}, {cursorJson}, {count}, {claimJson});";

        return await ExecuteInWarmWorkerAsync(jsScript, 15000, ct);
    }

    public static async Task<string?> FetchInstagramHighlightsInBrowserAsync(
        string urlOrUsername,
        List<string> highlightIds,
        Dictionary<string, string> titleMap,
        CancellationToken ct = default)
    {
        if (_isInteractiveLoginActive || !Directory.Exists(WebViewProfileDirectory) || highlightIds.Count == 0)
            return null;

        var cleanUser = urlOrUsername.Trim().TrimStart('@').Trim('/');
        if (cleanUser.Contains("instagram.com", StringComparison.OrdinalIgnoreCase))
        {
            var m = System.Text.RegularExpressions.Regex.Match(cleanUser, @"instagram\.com/([^/?#]+)");
            if (m.Success) cleanUser = m.Groups[1].Value;
        }
        if (string.IsNullOrWhiteSpace(cleanUser))
            return null;

        var idsJson = JsonSerializer.Serialize(highlightIds);
        var titlesJson = JsonSerializer.Serialize(titleMap);
        var claimJson = JsonSerializer.Serialize(GetSavedWwwClaim());
        var prelude = BuildWarmWorkerJsPrelude();
        var jsScript = $@"
(function(pendingHlIds, titleMap, initialClaim) {{
{prelude}
    (async function() {{
        try {{
            var ig = createIgClient(initialClaim);
            var items = [];
            var seen = {{}};

            async function fetchBatch(reelIds) {{
                var data = await ig.igGql('PolarisStoriesV3ReelPageStandaloneQuery', IG_DOC_IDS.storiesAndHighlights, {{
                    is_highlight: true,
                    media_id: null,
                    reel_ids_arr: reelIds,
                    __relay_internal__pv__PolarisCommunityNoteStoriesLabelEnabledrelayprovider: false
                }});
                var conn = data && data.data && (data.data.xdt_api__v1__feed__reels_media || data.data);
                var arr = (conn && conn.reels_media) || [];
                var parsedAny = false;
                for (var g = 0; g < arr.length; g++) {{
                    var reel = arr[g];
                    if (!reel || !Array.isArray(reel.items)) continue;
                    var gid = String(reel.id || reelIds[g] || '');
                    if (gid.indexOf('highlight:') !== 0) gid = 'highlight:' + gid;
                    var gtitle = reel.title || titleMap[gid] || 'Highlight';
                    for (var m = 0; m < reel.items.length; m++) {{
                        var node = reel.items[m];
                        var pk = String((node && (node.pk || node.id)) || '');
                        if (pk.indexOf('_') !== -1) pk = pk.split('_')[0];
                        if (!pk || seen[pk]) continue;
                        var thumb = pickImg(node);
                        var vid = pickVid(node);
                        if (!thumb && !vid) continue;
                        seen[pk] = true;
                        var isVid = Boolean(vid || node.media_type === 2 || node.is_video);
                        var mediaUrl = isVid ? (vid || thumb) : (thumb || vid);
                        var ts = node.taken_at || node.taken_at_timestamp;
                        items.push({{
                            id: pk,
                            shortcode: pk,
                            title: gtitle + ' #' + (m + 1),
                            thumbnail_url: thumb || mediaUrl,
                            media_url: mediaUrl,
                            category: 'Highlight',
                            is_video: isVid,
                            is_carousel: false,
                            carousel_count: 1,
                            carousel_urls: [mediaUrl],
                            album_title: gtitle,
                            album_id: gid,
                            date: ts ? new Date(Number(ts) * 1000).toISOString() : null
                        }});
                        parsedAny = true;
                    }}
                }}
                return parsedAny;
            }}

            for (var b = 0; b < pendingHlIds.length; b += 3) {{
                var batch = pendingHlIds.slice(b, b + 3);
                if (b > 0) await sleep(600 + Math.floor(Math.random() * 450));
                var ok = await fetchBatch(batch);
                if (!ok) {{
                    for (var bi = 0; bi < batch.length; bi++) {{
                        await sleep(500 + Math.floor(Math.random() * 350));
                        await fetchBatch([batch[bi]]);
                    }}
                }}
            }}

            finish({{ success: true, items: items }});
        }} catch (err) {{
            if (err && err.__secFlag) {{
                finish({{ success: false, security_flag: true, items: [], error: String(err.message || 'Instagram security checkpoint') }});
            }} else {{
                finish({{ success: false, items: [], error: String(err) }});
            }}
        }}
    }})();
}})({idsJson}, {titlesJson}, {claimJson});";

        return await ExecuteInWarmWorkerAsync(jsScript, 35000, ct);
    }

    public static async Task<string?> FetchPrivateProfileFeedAsync(string username)
    {
        return await ExtractProfileInBrowserJsAsync(username, 50);
    }

    public static async Task<string> EnsureCookiesExportedAsync()
    {
        if (File.Exists(DefaultCookiesFilePath))
        {
            var clean = GetCleanCookieString();
            if (!string.IsNullOrWhiteSpace(clean)) return clean;
        }

        if (_isInteractiveLoginActive || !Directory.Exists(WebViewProfileDirectory))
            return string.Empty;

        await WebViewLock.WaitAsync();
        try
        {
            var tcs = new TaskCompletionSource<string>();
            var thread = new Thread(() =>
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                dispatcher.InvokeAsync(async () =>
                {
                    Window? win = null;
                    try
                    {
                        var env = await CoreWebView2Environment.CreateAsync(userDataFolder: WebViewProfileDirectory);
                        var webView = new WebView2();
                        win = new Window
                        {
                            Width = 10,
                            Height = 10,
                            Left = -15000,
                            Top = -15000,
                            WindowStyle = WindowStyle.None,
                            ShowInTaskbar = false,
                            ShowActivated = false,
                            Content = webView
                        };
                        win.Show();
                        await webView.EnsureCoreWebView2Async(env);
                        var cookies = await webView.CoreWebView2.CookieManager.GetCookiesAsync("https://www.instagram.com");
                        if (cookies != null && cookies.Count > 0)
                        {
                            ExportNetscapeCookies(cookies);
                            var full = string.Join("; ", cookies.Select(c => $"{c.Name}={c.Value}"));
                            tcs.TrySetResult(full);
                        }
                        else
                        {
                            tcs.TrySetResult(string.Empty);
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[InstagramAuth] EnsureCookiesExported error: {ex.Message}");
                        tcs.TrySetResult(string.Empty);
                    }
                    finally
                    {
                        try { win?.Close(); } catch { }
                        dispatcher.InvokeShutdown();
                    }
                });
                Dispatcher.Run();
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();

            var completedTask = await Task.WhenAny(tcs.Task, Task.Delay(5000));
            if (completedTask == tcs.Task)
            {
                return await tcs.Task;
            }
            return string.Empty;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[InstagramAuth] EnsureCookiesExported ex: {ex.Message}");
            return string.Empty;
        }
        finally
        {
            WebViewLock.Release();
        }
    }
}
