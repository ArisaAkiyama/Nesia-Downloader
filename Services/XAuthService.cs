using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using NesiaDownloader.Models;

namespace NesiaDownloader.Services;

public interface IXAuthService
{
    Task<string?> LoginAndGetSessionAsync();
    Task LogoutAsync();
    Task ClearSessionAsync() => LogoutAsync();
    bool IsLoggedIn { get; }
    string? CurrentAuthToken { get; }
    string? CurrentUsername { get; }
    string? CookiesFilePath { get; }
    event Action<string>? OnSessionChanged;
}

public sealed class XAuthService(IStorageService storageService) : IXAuthService
{
    public event Action<string>? OnSessionChanged;

    public string? CurrentAuthToken => storageService.GetSettings().XAuthToken;

    public string? CurrentUsername => storageService.GetSettings().XUsername;

    public bool IsLoggedIn => !string.IsNullOrWhiteSpace(CurrentAuthToken);

    public string? CookiesFilePath
    {
        get
        {
            var p = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NesiaDownloader",
                "cookies_x.txt"
            );
            return File.Exists(p) ? p : null;
        }
    }

    public Task<string?> LoginAndGetSessionAsync()
    {
        var tcs = new TaskCompletionSource<string?>();

        Application.Current.Dispatcher.Invoke(() =>
        {
            try
            {
                bool isDark = string.Equals(storageService.GetSettings().ThemeMode, "dark", StringComparison.OrdinalIgnoreCase);
                var bgRgb = isDark ? Color.FromRgb(16, 16, 16) : Color.FromRgb(255, 255, 255);

                var window = new Window
                {
                    Title = "Sign in to X",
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
                            var cookiesX = await webView.CoreWebView2.CookieManager.GetCookiesAsync("https://x.com");
                            var cookiesTwitter = await webView.CoreWebView2.CookieManager.GetCookiesAsync("https://twitter.com");

                            var allCookies = cookiesX.Concat(cookiesTwitter)
                                .GroupBy(c => $"{c.Domain}_{c.Name}")
                                .Select(g => g.First())
                                .ToList();

                            var authCookie = allCookies.FirstOrDefault(c => c.Name == "auth_token");
                            if (authCookie != null && !string.IsNullOrWhiteSpace(authCookie.Value) && authCookie.Value.Length > 10)
                            {
                                isDone = true;
                                timer.Stop();
                                var token = authCookie.Value;

                                // Simpan file cookies format Netscape untuk yt-dlp & python
                                try
                                {
                                    ExportNetscapeCookies(allCookies);
                                }
                                catch (Exception ex)
                                {
                                    Console.WriteLine($"[XAuth] Export cookies error: {ex.Message}");
                                }

                                // Ambil screen name jika ada
                                string username = string.Empty;
                                var twidCookie = allCookies.FirstOrDefault(c => c.Name == "twid");
                                if (twidCookie != null && !string.IsNullOrWhiteSpace(twidCookie.Value))
                                {
                                    username = twidCookie.Value;
                                }

                                // Simpan ke pengaturan
                                var settings = storageService.GetSettings();
                                settings.XAuthToken = token;
                                if (!string.IsNullOrWhiteSpace(username))
                                {
                                    settings.XUsername = username;
                                }
                                storageService.SaveSettings(settings);

                                OnSessionChanged?.Invoke(token);
                                tcs.TrySetResult(token);

                                window.Close();
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[XAuth] Cookie check error: {ex.Message}");
                    }
                }

                timer.Tick += CheckCookies;

                window.Loaded += async (s, e) =>
                {
                    try
                    {
                        var userDataFolder = Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            "NesiaDownloader",
                            "XAuthWebView"
                        );
                        Directory.CreateDirectory(userDataFolder);

                        var env = await CoreWebView2Environment.CreateAsync(userDataFolder: userDataFolder);
                        await webView.EnsureCoreWebView2Async(env);
                        webView.CoreWebView2.Profile.PreferredColorScheme = isDark
                            ? CoreWebView2PreferredColorScheme.Dark
                            : CoreWebView2PreferredColorScheme.Light;

                        webView.CoreWebView2.NavigationCompleted += (ns, ne) =>
                        {
                            CheckCookies(null, EventArgs.Empty);
                        };

                        webView.CoreWebView2.Navigate("https://x.com/i/flow/login");
                        timer.Start();
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[XAuth] WebView2 error: {ex}");
                        timer.Stop();
                        MessageBox.Show(window,
                            $"Unable to open X sign-in:\n\n{ex.Message}\n\nMake sure Microsoft Edge WebView2 Runtime is installed.",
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
                    if (!isDone)
                    {
                        var existing = storageService.GetSettings().XAuthToken;
                        tcs.TrySetResult(!string.IsNullOrWhiteSpace(existing) ? existing : null);
                    }
                };

                window.Show();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[XAuth] Window show error: {ex}");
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
        var cookieFile = Path.Combine(appData, "cookies_x.txt");

        var sb = new StringBuilder();
        sb.AppendLine("# Netscape HTTP Cookie File");
        sb.AppendLine("# Created by Nesia Downloader XAuthService");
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

        File.WriteAllText(cookieFile, sb.ToString(), new UTF8Encoding(false));
    }

    public async Task LogoutAsync()
    {
        var settings = storageService.GetSettings();
        settings.XAuthToken = string.Empty;
        settings.XUsername = string.Empty;
        storageService.SaveSettings(settings);

        try
        {
            var appData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NesiaDownloader"
            );
            var cookieFile = Path.Combine(appData, "cookies_x.txt");
            if (File.Exists(cookieFile))
            {
                File.Delete(cookieFile);
            }

            var userDataFolder = Path.Combine(appData, "XAuthWebView");
            if (Directory.Exists(userDataFolder))
            {
                try { Directory.Delete(userDataFolder, true); } catch { }
            }
        }
        catch { }

        OnSessionChanged?.Invoke(string.Empty);
        await Task.CompletedTask;
    }
}
