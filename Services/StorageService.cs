using System.IO;
using System.Text.Json;
using NesiaDownloader.Models;

namespace NesiaDownloader.Services;

public interface IStorageService
{
    event Action? OnHistoryChanged;
    AppSettings GetSettings();
    void SaveSettings(AppSettings settings);
    List<HistoryRecord> GetHistory();
    void AddHistory(HistoryRecord record);
    void DeleteHistory(Guid id);
    void ClearFailedHistory();
    void ClearHistory();
}

public sealed class StorageService : IStorageService
{
    private const int MaxHistoryRecords = 1000;
    private readonly string _storageDir;
    private readonly string _settingsFile;
    private readonly string _historyFile;
    private AppSettings _cachedSettings;
    private readonly List<HistoryRecord> _cachedHistory = [];
    private readonly object _lock = new();

    public event Action? OnHistoryChanged;

    public StorageService(string? storageDir = null)
    {
        _storageDir = !string.IsNullOrWhiteSpace(storageDir)
            ? storageDir
            : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), 
                "NesiaDownloader");

        Directory.CreateDirectory(_storageDir);
        _settingsFile = Path.Combine(_storageDir, "settings.json");
        _historyFile = Path.Combine(_storageDir, "history.json");

        _cachedSettings = LoadSettingsInternal();
        _cachedHistory = LoadHistoryInternal();
    }

    public AppSettings GetSettings()
    {
        lock (_lock)
        {
            return _cachedSettings;
        }
    }

    public void SaveSettings(AppSettings settings)
    {
        lock (_lock)
        {
            _cachedSettings = settings;
            try
            {
                var toSave = new AppSettings
                {
                    DownloadFolderPath = settings.DownloadFolderPath,
                    MaxConcurrentDownloads = settings.MaxConcurrentDownloads,
                    DefaultQuality = settings.DefaultQuality,
                    AutoDetectClipboard = settings.AutoDetectClipboard,
                    ShowNotifications = settings.ShowNotifications,
                    ThemeMode = settings.ThemeMode,
                    SidebarCollapsed = settings.SidebarCollapsed,
                    InstagramSessionId = DataProtectionHelper.Protect(settings.InstagramSessionId),
                    TikTokSessionId = DataProtectionHelper.Protect(settings.TikTokSessionId),
                    XAuthToken = DataProtectionHelper.Protect(settings.XAuthToken),
                    XUsername = settings.XUsername
                };

                var json = JsonSerializer.Serialize(toSave, new JsonSerializerOptions { WriteIndented = true });
                var tempFile = _settingsFile + ".tmp";
                File.WriteAllText(tempFile, json);
                File.Move(tempFile, _settingsFile, overwrite: true);
            }
            catch { /* Ignore write errors */ }
        }
    }

    public List<HistoryRecord> GetHistory()
    {
        lock (_lock)
        {
            return [.. _cachedHistory];
        }
    }

    public void AddHistory(HistoryRecord record)
    {
        lock (_lock)
        {
            _cachedHistory.Insert(0, record);
            if (_cachedHistory.Count > MaxHistoryRecords)
            {
                _cachedHistory.RemoveRange(MaxHistoryRecords, _cachedHistory.Count - MaxHistoryRecords);
            }
            SaveHistoryInternal();
        }

        NotifyHistoryChanged();
    }

    public void DeleteHistory(Guid id)
    {
        bool changed = false;
        lock (_lock)
        {
            var removed = _cachedHistory.RemoveAll(h => h.Id == id);
            if (removed > 0)
            {
                SaveHistoryInternal();
                changed = true;
            }
        }

        if (changed)
        {
            NotifyHistoryChanged();
        }
    }

    public void ClearFailedHistory()
    {
        bool changed = false;
        lock (_lock)
        {
            var removed = _cachedHistory.RemoveAll(h => !h.IsSuccess);
            if (removed > 0)
            {
                SaveHistoryInternal();
                changed = true;
            }
        }

        if (changed)
        {
            NotifyHistoryChanged();
        }
    }

    public void ClearHistory()
    {
        lock (_lock)
        {
            _cachedHistory.Clear();
            SaveHistoryInternal();
        }

        NotifyHistoryChanged();
    }

    private void NotifyHistoryChanged()
    {
        try
        {
            OnHistoryChanged?.Invoke();
        }
        catch { }
    }

    private AppSettings LoadSettingsInternal()
    {
        try
        {
            if (File.Exists(_settingsFile))
            {
                var json = File.ReadAllText(_settingsFile);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json);
                if (loaded is not null)
                {
                    loaded.InstagramSessionId = DataProtectionHelper.Unprotect(loaded.InstagramSessionId);
                    loaded.TikTokSessionId = DataProtectionHelper.Unprotect(loaded.TikTokSessionId);
                    loaded.XAuthToken = DataProtectionHelper.Unprotect(loaded.XAuthToken);
                    return loaded;
                }
            }
        }
        catch { }

        var defaults = new AppSettings();
        Directory.CreateDirectory(defaults.DownloadFolderPath);
        return defaults;
    }

    private List<HistoryRecord> LoadHistoryInternal()
    {
        try
        {
            if (File.Exists(_historyFile))
            {
                var json = File.ReadAllText(_historyFile);
                var loaded = JsonSerializer.Deserialize<List<HistoryRecord>>(json);
                if (loaded is not null)
                {
                    if (loaded.Count > MaxHistoryRecords)
                    {
                        loaded.RemoveRange(MaxHistoryRecords, loaded.Count - MaxHistoryRecords);
                    }
                    return loaded;
                }
            }
        }
        catch { }

        return [];
    }

    private void SaveHistoryInternal()
    {
        try
        {
            var json = JsonSerializer.Serialize(_cachedHistory, new JsonSerializerOptions { WriteIndented = true });
            var tempFile = _historyFile + ".tmp";
            File.WriteAllText(tempFile, json);
            File.Move(tempFile, _historyFile, overwrite: true);
        }
        catch { }
    }
}
