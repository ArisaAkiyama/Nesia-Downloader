using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Web.WebView2.Core;
using NesiaDownloader.Interop;
using NesiaDownloader.IPC;
using NesiaDownloader.Services;
using Serilog;

namespace NesiaDownloader;

public partial class MainWindow : Window
{
    private const string VirtualHostName = "app.nesia.local";
    private const string MaximizeGeometryData = "M 0.5,0.5 L 9.5,0.5 L 9.5,9.5 L 0.5,9.5 Z";
    private const string RestoreGeometryData = "M 2.5,2.5 L 2.5,0.5 L 9.5,0.5 L 9.5,7.5 L 7.5,7.5 M 0.5,2.5 L 7.5,2.5 L 7.5,9.5 L 0.5,9.5 Z";

    // Carbon Monochrome Light Title Bar Brushes (Yomic v2)
    private static readonly SolidColorBrush LightTitleBg = new(Color.FromRgb(255, 255, 255));       // #FFFFFF
    private static readonly SolidColorBrush LightCanvasBg = new(Color.FromRgb(255, 255, 255));      // #FFFFFF
    private static readonly SolidColorBrush LightTitleBorder = new(Color.FromRgb(228, 228, 231));   // #E4E4E7
    private static readonly SolidColorBrush LightPrimaryInk = new(Color.FromRgb(31, 31, 31));       // #1F1F1F
    private static readonly SolidColorBrush LightCaptionHoverBg = new(Color.FromRgb(229, 229, 229));
    private static readonly SolidColorBrush LightCaptionPressedBg = new(Color.FromRgb(202, 202, 202));
    private static readonly SolidColorBrush LightCaptionHoverFg = new(Color.FromRgb(9, 9, 11));

    // Antigravity Carbon-Dark Title Bar Brushes (Yomic v2)
    private static readonly SolidColorBrush DarkTitleBg = new(Color.FromRgb(10, 10, 10));           // #0A0A0A
    private static readonly SolidColorBrush DarkCanvasBg = new(Color.FromRgb(16, 16, 16));          // #101010
    private static readonly SolidColorBrush DarkTitleBorder = new(Color.FromRgb(34, 34, 34));       // #222222
    private static readonly SolidColorBrush DarkPrimaryInk = new(Color.FromRgb(244, 244, 245));     // #F4F4F5
    private static readonly SolidColorBrush DarkCaptionHoverBg = new(Color.FromRgb(36, 36, 36));
    private static readonly SolidColorBrush DarkCaptionPressedBg = new(Color.FromRgb(50, 50, 50));
    private static readonly SolidColorBrush DarkCaptionHoverFg = new(Color.FromRgb(255, 255, 255));

    private readonly BackendIpcController _ipcController;
    private bool _proxyAttached;
    private bool _isDarkMode;

    public MainWindow()
    {
        InitializeComponent();
        AdaptWindowToMonitorWorkArea();

        // Pre-apply persisted theme before first paint
        var storage = App.Services.GetRequiredService<IStorageService>();
        var savedTheme = storage.GetSettings().ThemeMode;
        _isDarkMode = ResolveInitialDarkMode(savedTheme);
        ApplyTitleBarTheme(_isDarkMode);

        _ipcController = new BackendIpcController(this, App.Services, SendRawJsonToWebUi);

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        StateChanged += OnWindowStateChanged;
        Closed += (_, _) => _ipcController.Dispose();
    }

    private static bool ResolveInitialDarkMode(string? themeMode)
    {
        if (string.Equals(themeMode, "dark", StringComparison.OrdinalIgnoreCase))
            return true;
        if (string.Equals(themeMode, "system", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                if (key?.GetValue("AppsUseLightTheme") is int value)
                    return value == 0;
            }
            catch { }
        }
        return false;
    }

    private void AdaptWindowToMonitorWorkArea()
    {
        Rect workArea = SystemParameters.WorkArea;
        double maxWidth = Math.Max(640, workArea.Width - 24);
        double maxHeight = Math.Max(480, workArea.Height - 24);
        if (Width > maxWidth) Width = maxWidth;
        if (Height > maxHeight) Height = maxHeight;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.ApplyRoundedCorners(hwnd);
        NativeMethods.ApplyDarkMode(hwnd, _isDarkMode);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateMaximizeRestoreVisual();

        try
        {
            var userDataFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NesiaDownloader",
                "WebView2Main");
            Directory.CreateDirectory(userDataFolder);

            var env = await CoreWebView2Environment.CreateAsync(userDataFolder: userDataFolder);
            await AppWebView.EnsureCoreWebView2Async(env);

            var core = AppWebView.CoreWebView2;
            core.Settings.AreDevToolsEnabled = true;
            core.Settings.AreDefaultContextMenusEnabled = true;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;

            var webUiDir = Path.Combine(AppContext.BaseDirectory, "WebUI");
            if (!Directory.Exists(webUiDir))
            {
                var devFallback = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "WebUI"));
                if (Directory.Exists(devFallback))
                    webUiDir = devFallback;
            }

            core.SetVirtualHostNameToFolderMapping(
                VirtualHostName,
                webUiDir,
                CoreWebView2HostResourceAccessKind.Allow);

            AttachImageProxy(core);

            core.WebMessageReceived += OnWebMessageReceived;
            core.NavigationStarting += (_, navArgs) =>
            {
                if (!navArgs.Uri.StartsWith($"https://{VirtualHostName}/", StringComparison.OrdinalIgnoreCase))
                {
                    navArgs.Cancel = true;
                }
            };

            core.Navigate($"https://{VirtualHostName}/index.html");
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Failed to initialize WebView2");
            MessageBox.Show(
                $"Failed to initialize WebView2 runtime:\n\n{ex.Message}\n\nPlease ensure Microsoft Edge WebView2 Runtime is installed.",
                "Nesia Downloader",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        UpdateMaximizeRestoreVisual();

        // Prevent border clipping when maximized with WindowChrome
        RootLayoutGrid.Margin = WindowState == WindowState.Maximized
            ? new Thickness(7)
            : new Thickness(0);

        var windowManager = App.Services.GetService<IWindowManagerService>();
        windowManager?.NotifyWindowStateChanged();
    }

    private void UpdateMaximizeRestoreVisual()
    {
        bool isMax = WindowState == WindowState.Maximized;
        MaxRestoreIconPath.Data = Geometry.Parse(isMax ? RestoreGeometryData : MaximizeGeometryData);
        MaxRestoreCaptionBtn.ToolTip = isMax ? "Restore" : "Maximize";
    }

    private void OnMinimizeButtonClick(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void OnMaximizeRestoreButtonClick(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void OnCloseButtonClick(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control && e.Key == Key.B)
        {
            SendEventToWebUi("event:toggle-sidebar", null);
            e.Handled = true;
        }
    }

    public void ApplyTitleBarTheme(bool isDark)
    {
        _isDarkMode = isDark;

        var titleBg = isDark ? DarkTitleBg : LightTitleBg;
        var canvasBg = isDark ? DarkCanvasBg : LightCanvasBg;
        var borderBrush = isDark ? DarkTitleBorder : LightTitleBorder;
        var inkBrush = isDark ? DarkPrimaryInk : LightPrimaryInk;

        Background = canvasBg;
        RootLayoutGrid.Background = canvasBg;
        TitleBarBorder.Background = titleBg;
        TitleBarBorder.BorderBrush = borderBrush;
        TitleBarAppNameText.Foreground = inkBrush;

        MinimizeCaptionBtn.Foreground = inkBrush;
        MaxRestoreCaptionBtn.Foreground = inkBrush;
        CloseCaptionBtn.Foreground = inkBrush;

        Resources["CaptionBtnHoverBg"] = isDark ? DarkCaptionHoverBg : LightCaptionHoverBg;
        Resources["CaptionBtnPressedBg"] = isDark ? DarkCaptionPressedBg : LightCaptionPressedBg;
        Resources["CaptionBtnHoverFg"] = isDark ? DarkCaptionHoverFg : LightCaptionHoverFg;

        AppWebView.DefaultBackgroundColor = isDark
            ? System.Drawing.Color.FromArgb(255, 16, 16, 16)
            : System.Drawing.Color.FromArgb(255, 255, 255, 255);

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            NativeMethods.ApplyDarkMode(hwnd, isDark);
        }
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            var rawJson = e.TryGetWebMessageAsString();
            if (string.IsNullOrWhiteSpace(rawJson)) return;

            // Fast-path UI shell messages handled directly by MainWindow
            using (var doc = JsonDocument.Parse(rawJson))
            {
                if (doc.RootElement.TryGetProperty("type", out var typeProp))
                {
                    var type = typeProp.GetString();
                    if (string.Equals(type, "ui:theme-changed", StringComparison.Ordinal))
                    {
                        var mode = doc.RootElement.TryGetProperty("mode", out var modeProp)
                            ? modeProp.GetString()
                            : "light";
                        bool isDark = string.Equals(mode, "dark", StringComparison.OrdinalIgnoreCase);
                        Dispatcher.Invoke(() => ApplyTitleBarTheme(isDark));
                        return;
                    }
                }
            }

            _ = _ipcController.HandleMessageAsync(rawJson);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Malformed IPC web message received.");
        }
    }

    private void SendRawJsonToWebUi(string rawJson)
    {
        if (Dispatcher.CheckAccess())
        {
            PostMessageInternal(rawJson);
        }
        else
        {
            Dispatcher.BeginInvoke(() => PostMessageInternal(rawJson));
        }
    }

    private void PostMessageInternal(string rawJson)
    {
        try
        {
            AppWebView.CoreWebView2?.PostWebMessageAsString(rawJson);
        }
        catch
        {
            // Ignore transient WebView2 teardown errors
        }
    }

    private void SendEventToWebUi(string eventType, object? payload)
    {
        var json = JsonSerializer.Serialize(new { type = eventType, payload }, IpcJson.Options);
        SendRawJsonToWebUi(json);
    }

    private static readonly System.Net.Http.HttpClient MediaProxyClient = new(new System.Net.Http.HttpClientHandler
    {
        AllowAutoRedirect = true
    })
    {
        Timeout = TimeSpan.FromSeconds(30)
    };

    private void AttachImageProxy(CoreWebView2 coreWebView2)
    {
        if (_proxyAttached) return;
        _proxyAttached = true;

        try
        {
            string[] cdnPatterns =
            [
                "*://*.fbcdn.net/*",
                "*://*.cdninstagram.com/*",
                "*://*.tiktokcdn.com/*",
                "*://*.tiktokcdn-eu.com/*",
                "*://*.tiktokcdn-us.com/*",
                "*://*.tiktokv.com/*",
                "*://*.byteoversea.com/*",
                "*://*.ibytedtos.com/*"
            ];

            foreach (var pattern in cdnPatterns)
            {
                coreWebView2.AddWebResourceRequestedFilter(pattern, CoreWebView2WebResourceContext.Image);
                coreWebView2.AddWebResourceRequestedFilter(pattern, CoreWebView2WebResourceContext.Media);
            }

            var imageCache = App.Services.GetService<IImageCacheService>();

            coreWebView2.WebResourceRequested += async (_, args) =>
            {
                var uri = args.Request?.Uri;
                bool isTikTokCdn = !string.IsNullOrEmpty(uri) &&
                    (uri.Contains("tiktokcdn.com", StringComparison.OrdinalIgnoreCase) ||
                     uri.Contains("tiktokcdn-eu.com", StringComparison.OrdinalIgnoreCase) ||
                     uri.Contains("tiktokcdn-us.com", StringComparison.OrdinalIgnoreCase) ||
                     uri.Contains("tiktokv.com", StringComparison.OrdinalIgnoreCase) ||
                     uri.Contains("byteoversea.com", StringComparison.OrdinalIgnoreCase) ||
                     uri.Contains("ibytedtos.com", StringComparison.OrdinalIgnoreCase));
                bool isInstagramCdn = !string.IsNullOrEmpty(uri) &&
                    (uri.Contains("fbcdn.net", StringComparison.OrdinalIgnoreCase) ||
                     uri.Contains("cdninstagram.com", StringComparison.OrdinalIgnoreCase));

                if (string.IsNullOrEmpty(uri) || (!isInstagramCdn && !isTikTokCdn))
                {
                    return;
                }

                var deferral = args.GetDeferral();
                try
                {
                    if (args.ResourceContext == CoreWebView2WebResourceContext.Media)
                    {
                        using var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, uri);
                        req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
                        if (isTikTokCdn)
                        {
                            req.Headers.TryAddWithoutValidation("Referer", "https://www.tiktok.com/");
                            var ttCookies = TikTokAuthService.GetCleanCookieString();
                            if (!string.IsNullOrWhiteSpace(ttCookies))
                            {
                                req.Headers.TryAddWithoutValidation("Cookie", ttCookies);
                            }
                        }
                        else if (isInstagramCdn)
                        {
                            req.Headers.TryAddWithoutValidation("Referer", "https://www.instagram.com/");
                        }

                        // Cap open-ended Range requests (bytes=N-) to fast 2MB chunks so long Reels/videos start immediately without buffering 50MB in RAM
                        const long ChunkSizeBytes = 2 * 1024 * 1024;
                        string rangeHeader = "bytes=0-" + (ChunkSizeBytes - 1);
                        if (args.Request?.Headers != null && args.Request.Headers.Contains("Range"))
                        {
                            var rawRange = args.Request.Headers.GetHeader("Range");
                            var m = System.Text.RegularExpressions.Regex.Match(rawRange ?? string.Empty, @"bytes=(\d+)-(\d*)");
                            if (m.Success && long.TryParse(m.Groups[1].Value, out var start))
                            {
                                if (long.TryParse(m.Groups[2].Value, out var end) && end >= start)
                                {
                                    var cappedEnd = Math.Min(end, start + ChunkSizeBytes - 1);
                                    rangeHeader = $"bytes={start}-{cappedEnd}";
                                }
                                else
                                {
                                    rangeHeader = $"bytes={start}-{start + ChunkSizeBytes - 1}";
                                }
                            }
                        }
                        req.Headers.TryAddWithoutValidation("Range", rangeHeader);

                        using var resp = await MediaProxyClient.SendAsync(req, System.Net.Http.HttpCompletionOption.ResponseHeadersRead);
                        var bytes = await resp.Content.ReadAsByteArrayAsync();
                        var ms = new System.IO.MemoryStream(bytes);
                        var ct = resp.Content.Headers.ContentType?.ToString() ?? "video/mp4";
                        var headerLines = new List<string>
                        {
                            $"Content-Type: {ct}",
                            $"Content-Length: {bytes.Length}",
                            "Accept-Ranges: bytes",
                            "Access-Control-Allow-Origin: *",
                            "Cross-Origin-Resource-Policy: cross-origin"
                        };
                        if (resp.Content.Headers.ContentRange != null)
                        {
                            headerLines.Add($"Content-Range: {resp.Content.Headers.ContentRange}");
                        }
                        args.Response = coreWebView2.Environment.CreateWebResourceResponse(
                            ms,
                            (int)resp.StatusCode,
                            resp.ReasonPhrase ?? "OK",
                            string.Join("\r\n", headerLines));
                        return;
                    }

                    if (imageCache == null) return;
                    var stream = await imageCache.GetImageStreamAsync(uri);
                    if (stream != null)
                    {
                        var contentType = uri.Contains(".webp", StringComparison.OrdinalIgnoreCase) ? "image/webp"
                            : (uri.Contains(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "image/jpeg");
                        var headers = $"Content-Type: {contentType}\r\nAccess-Control-Allow-Origin: *\r\nCross-Origin-Resource-Policy: cross-origin";
                        args.Response = coreWebView2.Environment.CreateWebResourceResponse(stream, 200, "OK", headers);
                    }
                }
                catch (Exception ex)
                {
                    Log.Debug(ex, "Media/Image proxy error for {Uri}", uri);
                }
                finally
                {
                    deferral.Complete();
                }
            };
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to attach CDN image/media proxy.");
        }
    }
}
