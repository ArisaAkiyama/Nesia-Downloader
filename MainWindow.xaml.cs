using System.IO;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using NesiaDownloader.Services;

namespace NesiaDownloader;

public partial class MainWindow : Window
{
    private bool _proxyAttached = false;

    public MainWindow()
    {
        InitializeComponent();

        StateChanged += (s, e) =>
        {
            var windowManager = App.Services.GetService(typeof(IWindowManagerService)) as WindowManagerService;
            windowManager?.NotifyWindowStateChanged();
        };

        Loaded += async (s, e) =>
        {
            try
            {
                if (blazorWebView?.WebView != null)
                {
                    blazorWebView.WebView.CoreWebView2InitializationCompleted += (ws, we) =>
                    {
                        if (we.IsSuccess)
                        {
                            AttachImageProxy(blazorWebView.WebView.CoreWebView2);
                        }
                    };

                    if (blazorWebView.WebView.CoreWebView2 != null)
                    {
                        AttachImageProxy(blazorWebView.WebView.CoreWebView2);
                    }
                    else
                    {
                        await blazorWebView.WebView.EnsureCoreWebView2Async();
                        AttachImageProxy(blazorWebView.WebView.CoreWebView2);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[MainWindow] WebView2 initialization notice: {ex.Message}");
            }
        };
    }

    private void AttachImageProxy(CoreWebView2? coreWebView2)
    {
        if (coreWebView2 == null || _proxyAttached) return;
        _proxyAttached = true;

        try
        {
            coreWebView2.AddWebResourceRequestedFilter("*://*.fbcdn.net/*", CoreWebView2WebResourceContext.Image);
            coreWebView2.AddWebResourceRequestedFilter("*://*.cdninstagram.com/*", CoreWebView2WebResourceContext.Image);
            coreWebView2.AddWebResourceRequestedFilter("*://*.tiktokcdn.com/*", CoreWebView2WebResourceContext.Image);
            coreWebView2.AddWebResourceRequestedFilter("*://*.tiktokcdn-eu.com/*", CoreWebView2WebResourceContext.Image);
            coreWebView2.AddWebResourceRequestedFilter("*://*.byteoversea.com/*", CoreWebView2WebResourceContext.Image);
            coreWebView2.AddWebResourceRequestedFilter("*://*.ibytedtos.com/*", CoreWebView2WebResourceContext.Image);

            var imageCache = App.Services.GetService(typeof(IImageCacheService)) as IImageCacheService;

            coreWebView2.WebResourceRequested += async (sender, args) =>
            {
                if (imageCache == null) return;

                var uri = args.Request?.Uri;
                if (string.IsNullOrEmpty(uri) ||
                    !(uri.Contains("fbcdn.net", StringComparison.OrdinalIgnoreCase) ||
                      uri.Contains("cdninstagram.com", StringComparison.OrdinalIgnoreCase) ||
                      uri.Contains("tiktokcdn.com", StringComparison.OrdinalIgnoreCase) ||
                      uri.Contains("tiktokcdn-eu.com", StringComparison.OrdinalIgnoreCase) ||
                      uri.Contains("byteoversea.com", StringComparison.OrdinalIgnoreCase) ||
                      uri.Contains("ibytedtos.com", StringComparison.OrdinalIgnoreCase)))
                {
                    return;
                }

                var deferral = args.GetDeferral();
                try
                {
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
                    Console.WriteLine($"[WebResourceRequested] Image proxy error: {ex.Message}");
                }
                finally
                {
                    deferral.Complete();
                }
            };

            Console.WriteLine("[MainWindow] Instagram image proxy attached successfully.");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[MainWindow] Failed to attach image proxy: {ex.Message}");
        }
    }
}