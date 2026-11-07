using System.IO;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NesiaDownloader.Services;
using Serilog;

namespace NesiaDownloader;

public partial class App : Application
{
    public static IServiceProvider Services { get; private set; } = null!;

    public App()
    {
        var logDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "NesiaDownloader",
            "logs");
        Directory.CreateDirectory(logDirectory);

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .WriteTo.File(
                path: Path.Combine(logDirectory, "app-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 7,
                outputTemplate: "[{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} {Level:u3}] {Message:lj}{NewLine}{Exception}")
            .CreateLogger();

        Log.Information("Nesia Downloader initializing...");

        AppDomain.CurrentDomain.UnhandledException += (s, e) =>
        {
            var ex = e.ExceptionObject as Exception;
            Log.Fatal(ex, "AppDomain Unhandled Exception");
            Log.CloseAndFlush();
        };

        DispatcherUnhandledException += (s, e) =>
        {
            Log.Fatal(e.Exception, "Dispatcher Unhandled Exception");
            MessageBox.Show(e.Exception.Message, "Nesia Downloader Error", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        };
    }

    private void Application_Startup(object sender, StartupEventArgs e)
    {
        try
        {
            // Check for --parent-pid argument to tie lifecycle with launcher console
            int parentPid = -1;
            for (int i = 0; i < e.Args.Length; i++)
            {
                if (e.Args[i] == "--parent-pid" && i + 1 < e.Args.Length && int.TryParse(e.Args[i + 1], out var parsed))
                {
                    parentPid = parsed;
                    break;
                }
            }

            if (parentPid > 0)
            {
                try
                {
                    var parent = System.Diagnostics.Process.GetProcessById(parentPid);
                    Task.Run(async () =>
                    {
                        try
                        {
                            while (!parent.HasExited)
                            {
                                await Task.Delay(500);
                            }
                        }
                        catch { }

                        Application.Current?.Dispatcher.Invoke(() =>
                        {
                            Application.Current.Shutdown();
                        });
                        Environment.Exit(0);
                    });
                }
                catch { }
            }

            var services = new ServiceCollection();

            // Register Blazor WebView services for WPF
            services.AddWpfBlazorWebView();

            // Logging
            services.AddLogging(loggingBuilder => loggingBuilder.AddSerilog(dispose: true));

            // Register Core Services
            services.AddSingleton<IStorageService, StorageService>();
            services.AddSingleton<IImageCacheService, ImageCacheService>();
            services.AddSingleton<IJsEngineService, JsEngineService>();
            services.AddSingleton<IUrlDetectorService, UrlDetectorService>();
            services.AddSingleton<ITikTokScraperEngine, TikTokScraperEngine>();
            services.AddSingleton<IXScraperEngine, XScraperEngine>();
            services.AddSingleton<IYouTubeScraperEngine, YouTubeScraperEngine>();
            services.AddSingleton<IYtDlpEngine, YtDlpEngine>();
            services.AddSingleton<IFileVerifierService, FileVerifierService>();
            services.AddSingleton<IDownloadQueueManager, DownloadQueueManager>();
            services.AddSingleton<IClipboardService, ClipboardService>();
            services.AddSingleton<IWindowManagerService, WindowManagerService>();
            services.AddSingleton<IInstagramAuthService, InstagramAuthService>();
            services.AddSingleton<ITikTokAuthService, TikTokAuthService>();
            services.AddSingleton<IXAuthService, XAuthService>();

            Services = services.BuildServiceProvider();

            Resources.Add("services", Services);

            var mainWindow = new MainWindow();
            this.MainWindow = mainWindow;
            mainWindow.Show();
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Application Startup Error");
            Log.CloseAndFlush();
            MessageBox.Show(ex.ToString(), "Startup Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Log.Information("Nesia Downloader exiting cleanly.");
        Log.CloseAndFlush();
        base.OnExit(e);
    }
}
