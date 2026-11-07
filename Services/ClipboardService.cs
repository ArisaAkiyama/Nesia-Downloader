using System.Windows;
using NesiaDownloader.Models;

namespace NesiaDownloader.Services;

public interface IClipboardService
{
    event Action<string, PlatformType>? OnSupportedUrlDetected;
    void CheckClipboard();
    string? GetCurrentClipboardText();
}

public sealed class ClipboardService : IClipboardService
{
    private readonly IUrlDetectorService _urlDetector;
    private readonly IStorageService _storageService;
    private string _lastCheckedUrl = string.Empty;

    public event Action<string, PlatformType>? OnSupportedUrlDetected;

    public ClipboardService(IUrlDetectorService urlDetector, IStorageService storageService)
    {
        _urlDetector = urlDetector;
        _storageService = storageService;
    }

    public void CheckClipboard()
    {
        if (!_storageService.GetSettings().AutoDetectClipboard)
            return;

        var text = GetCurrentClipboardText();
        if (string.IsNullOrWhiteSpace(text) || text == _lastCheckedUrl)
            return;

        _lastCheckedUrl = text;
        var platform = _urlDetector.DetectPlatform(text);
        if (platform != PlatformType.Unknown)
        {
            OnSupportedUrlDetected?.Invoke(text, platform);
        }
    }

    public string? GetCurrentClipboardText()
    {
        try
        {
            if (Application.Current is not null && Application.Current.Dispatcher is not null)
            {
                return Application.Current.Dispatcher.Invoke(() =>
                {
                    if (Clipboard.ContainsText())
                        return Clipboard.GetText();
                    return null;
                });
            }
        }
        catch { }

        return null;
    }
}
