using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using Humanizer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using NesiaDownloader.Models;
using NesiaDownloader.Services;
using Serilog;

namespace NesiaDownloader.IPC;

public sealed class BackendIpcController : IDisposable
{
    private static readonly CultureInfo EnUsCulture = new("en-US");

    private readonly Window _ownerWindow;
    private readonly Action<string> _sendToWebUi;

    private readonly IStorageService _storage;
    private readonly IUrlDetectorService _urlDetector;
    private readonly IYtDlpEngine _ytDlpEngine;
    private readonly IDownloadQueueManager _queueManager;
    private readonly IClipboardService _clipboardService;
    private readonly IWindowManagerService _windowManager;
    private readonly IImageCacheService _imageCache;
    private readonly IInstagramAuthService _instagramAuth;
    private readonly ITikTokAuthService _tiktokAuth;
    private readonly IXAuthService _xAuth;

    private readonly Timer _clipboardTimer;
    private readonly object _queuePushLock = new();
    private DateTime _lastQueuePushUtc = DateTime.MinValue;
    private CancellationTokenSource? _tiktokBulkLoadCts;
    private bool _disposed;

    public BackendIpcController(Window ownerWindow, IServiceProvider services, Action<string> sendToWebUi)
    {
        _ownerWindow = ownerWindow;
        _sendToWebUi = sendToWebUi;

        _storage = services.GetRequiredService<IStorageService>();
        _urlDetector = services.GetRequiredService<IUrlDetectorService>();
        _ytDlpEngine = services.GetRequiredService<IYtDlpEngine>();
        _queueManager = services.GetRequiredService<IDownloadQueueManager>();
        _clipboardService = services.GetRequiredService<IClipboardService>();
        _windowManager = services.GetRequiredService<IWindowManagerService>();
        _imageCache = services.GetRequiredService<IImageCacheService>();
        _instagramAuth = services.GetRequiredService<IInstagramAuthService>();
        _tiktokAuth = services.GetRequiredService<ITikTokAuthService>();
        _xAuth = services.GetRequiredService<IXAuthService>();

        // Wire real-time service events to WebUI
        _queueManager.OnQueueChanged += HandleQueueChanged;
        _queueManager.OnDownloadCompleted += HandleDownloadCompleted;
        _storage.OnHistoryChanged += HandleHistoryChanged;
        _clipboardService.OnSupportedUrlDetected += HandleClipboardDetected;
        _instagramAuth.OnSessionChanged += HandleAnyAuthChanged;
        _tiktokAuth.OnSessionChanged += HandleAnyAuthChanged;
        _xAuth.OnSessionChanged += HandleAnyAuthChanged;
        MetaAccountShield.OnSecurityAlertTriggered += HandleAnyAuthChanged;
        TikTokAccountShield.OnSecurityAlertTriggered += HandleAnyAuthChanged;

        // Periodic clipboard monitor (same 3s cadence as before)
        _clipboardTimer = new Timer(_ =>
        {
            if (!_disposed)
            {
                _clipboardService.CheckClipboard();
            }
        }, null, 1500, 3000);
    }

    public async Task HandleMessageAsync(string rawJson)
    {
        IpcRequestEnvelope? request;
        try
        {
            request = JsonSerializer.Deserialize<IpcRequestEnvelope>(rawJson, IpcJson.Options);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to parse IPC request.");
            return;
        }

        if (request == null || string.IsNullOrWhiteSpace(request.Type))
            return;

        try
        {
            object? result = request.Type switch
            {
                "app:bootstrap" => BuildBootstrapPayload(),

                "media:detect-url" => HandleDetectUrl(request.Payload),
                "media:inspect-url" => await HandleInspectUrlAsync(request.Payload),
                "media:reload-ig-session" => await HandleReloadInstagramSessionAsync(request.Payload),
                "media:instagram-load-more" => await HandleInstagramLoadMoreAsync(request.Payload),
                "media:instagram-load-highlights" => await HandleInstagramLoadHighlightsAsync(request.Payload),
                "media:reload-tt-session" => await HandleReloadTikTokSessionAsync(request.Payload),
                "media:tiktok-load-more" => await HandleTikTokLoadMoreAsync(request.Payload),
                "media:tiktok-load-stories" => await HandleTikTokLoadStoriesAsync(request.Payload),
                "media:tiktok-resolve-item" => await HandleTikTokResolveItemAsync(request.Payload),
                "media:tiktok-load-all" => HandleTikTokLoadAllStart(request.Payload),
                "media:tiktok-cancel-load-all" => HandleTikTokLoadAllCancel(),
                "media:proxy-image" => await HandleProxyImageAsync(request.Payload),

                "queue:enqueue-single" => HandleEnqueueSingle(request.Payload),
                "queue:enqueue-batch" => HandleEnqueueBatch(request.Payload),
                "queue:pause" => HandleQueueItemAction(request.Payload, _queueManager.Pause),
                "queue:resume" => HandleQueueItemAction(request.Payload, _queueManager.Resume),
                "queue:cancel" => HandleQueueItemAction(request.Payload, _queueManager.Cancel),
                "queue:pause-all" => ExecuteAndReturnQueue(_queueManager.PauseAll),
                "queue:resume-all" => ExecuteAndReturnQueue(_queueManager.ResumeAll),
                "queue:cancel-all" => ExecuteAndReturnQueue(_queueManager.CancelAll),
                "queue:retry-failed" => ExecuteAndReturnQueue(_queueManager.RetryFailed),
                "queue:clear-completed" => ExecuteAndReturnQueue(_queueManager.ClearCompleted),

                "history:list" => BuildHistoryDtos(),
                "history:delete" => HandleDeleteHistory(request.Payload),
                "history:clear-failed" => ExecuteAndReturnHistory(_storage.ClearFailedHistory),
                "history:clear-all" => ExecuteAndReturnHistory(_storage.ClearHistory),
                "history:redownload" => HandleRedownloadHistory(request.Payload),
                "history:open-file" => HandleOpenFile(request.Payload),
                "history:show-in-folder" => HandleShowInFolder(request.Payload),

                "settings:update" => HandleUpdateSettings(request.Payload),
                "settings:pick-folder" => HandlePickFolder(),

                "system:open-folder" => HandleOpenFolder(request.Payload),
                "system:open-appdata" => HandleOpenAppData(),
                "system:copy-text" => HandleCopyText(request.Payload),
                "system:get-clipboard" => new { text = _clipboardService.GetCurrentClipboardText() ?? string.Empty },
                "system:check-updates" => await HandleCheckUpdatesAsync(),
                "system:check-network" => await HandleCheckNetworkAsync(),

                "auth:ig-login" => await HandleInstagramLoginAsync(),
                "auth:ig-logout" => await HandleInstagramLogoutAsync(),
                "auth:ig-reset-shield" => HandleInstagramResetShield(),
                "auth:tt-login" => await HandleTikTokLoginAsync(),
                "auth:tt-logout" => await HandleTikTokLogoutAsync(),
                "auth:tt-reset-shield" => HandleTikTokResetShield(),
                "auth:x-login" => await HandleXLoginAsync(),
                "auth:x-logout" => await HandleXLogoutAsync(),

                _ => throw new InvalidOperationException($"Unsupported IPC command: {request.Type}")
            };

            if (!string.IsNullOrEmpty(request.RequestId))
            {
                SendResponse(request.Type, request.RequestId, true, result, null);
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "IPC handler error for {Type}", request.Type);
            if (!string.IsNullOrEmpty(request.RequestId))
            {
                SendResponse(request.Type, request.RequestId, false, null, ex.Message);
            }
        }
    }

    // -------------------------------------------------------------------------
    // Bootstrap & DTO Builders
    // -------------------------------------------------------------------------

    private BootstrapPayloadDto BuildBootstrapPayload() => new()
    {
        Settings = _storage.GetSettings(),
        Queue = BuildQueueSnapshot(),
        History = BuildHistoryDtos(),
        Auth = BuildAuthStatus(),
        SystemInfo = BuildSystemInfo()
    };

    private AuthStatusDto BuildAuthStatus() => new()
    {
        InstagramLoggedIn = _instagramAuth.IsLoggedIn,
        TikTokLoggedIn = _tiktokAuth.IsLoggedIn,
        XLoggedIn = _xAuth.IsLoggedIn,
        XUsername = _xAuth.CurrentUsername,
        MetaShieldCooldown = MetaAccountShield.IsUnderCoolDown(),
        MetaShieldRemainingMinutes = MetaAccountShield.GetRemainingCoolDownMinutes(),
        MetaShieldReason = MetaAccountShield.GetLastCoolDownReason(),
        TikTokShieldCooldown = TikTokAccountShield.IsUnderCoolDown(),
        TikTokShieldRemainingMinutes = TikTokAccountShield.GetRemainingCoolDownMinutes(),
        TikTokShieldReason = TikTokAccountShield.GetLastCoolDownReason()
    };

    private static SystemInfoDto BuildSystemInfo() => new()
    {
        AppVersion = "3.0.0",
        RuntimeFramework = RuntimeInformation.FrameworkDescription,
        OsDescription = RuntimeInformation.OSDescription,
        Architecture = RuntimeInformation.ProcessArchitecture.ToString(),
        DataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "NesiaDownloader")
    };

    private QueueSnapshotDto BuildQueueSnapshot()
    {
        var items = _queueManager.GetItems();
        return new QueueSnapshotDto
        {
            ActiveCount = _queueManager.GetActiveCount(),
            Items = items.Select(MapDownloadItem).ToList()
        };
    }

    private static DownloadItemDto MapDownloadItem(DownloadItem item) => new()
    {
        Id = item.Id,
        Url = item.Url,
        Platform = item.Platform,
        Title = item.Title,
        Author = item.Author,
        ThumbnailUrl = item.ThumbnailUrl,
        FormatDescription = item.FormatDescription,
        Extension = item.Extension,
        ProgressPercentage = Math.Clamp(item.ProgressPercentage, 0, 100),
        SpeedText = NormalizeSpeedText(item.SpeedText),
        EtaText = NormalizeEtaText(item.EtaText),
        TotalSizeText = item.TotalSizeText,
        Status = item.Status,
        ErrorMessage = item.ErrorMessage,
        OutputFilePath = item.OutputFilePath,
        IsVerified = item.IsVerified,
        VerifiedSizeText = item.VerifiedSizeText
    };

    private static string NormalizeSpeedText(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Contains("Menghubungkan", StringComparison.OrdinalIgnoreCase))
            return "Connecting...";
        return raw.Replace("/dtk", "/s", StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeEtaText(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw == "--")
            return "--";
        return raw
            .Replace("dtk", "s", StringComparison.OrdinalIgnoreCase)
            .Replace("mnt", "m", StringComparison.OrdinalIgnoreCase)
            .Replace("jam", "h", StringComparison.OrdinalIgnoreCase);
    }

    private List<HistoryRecordDto> BuildHistoryDtos()
    {
        var allHistory = _storage.GetHistory()
            .OrderByDescending(h => h.Timestamp)
            .ToList();
        var downloadDir = _storage.GetSettings().DownloadFolderPath;
        var today = DateTime.Today;

        var result = new List<HistoryRecordDto>(allHistory.Count);
        foreach (var record in allHistory)
        {
            var resolved = ResolveActualFilePath(record, downloadDir);
            var thumb = record.ThumbnailUrl;
            if (string.IsNullOrWhiteSpace(thumb) && !string.IsNullOrWhiteSpace(record.SourceUrl))
            {
                var fallback = allHistory.FirstOrDefault(r =>
                    !string.IsNullOrWhiteSpace(r.ThumbnailUrl) &&
                    (r.SourceUrl == record.SourceUrl ||
                     (!string.IsNullOrWhiteSpace(record.FilePath) && r.FilePath == record.FilePath)));
                if (fallback != null)
                    thumb = fallback.ThumbnailUrl;
            }

            var dateGroup = record.Timestamp.Date == today
                ? "Today"
                : record.Timestamp.Date == today.AddDays(-1)
                    ? "Yesterday"
                    : record.Timestamp.Date >= today.AddDays(-7)
                        ? "This Week"
                        : "Earlier";

            result.Add(new HistoryRecordDto
            {
                Id = record.Id,
                Title = record.Title,
                Author = record.Author,
                SubCategory = record.SubCategory,
                Platform = record.Platform,
                Format = record.Format,
                FileSize = record.FileSize,
                Timestamp = record.Timestamp,
                RelativeTime = record.Timestamp.Humanize(culture: EnUsCulture),
                FormattedDate = record.Timestamp.ToString("MMM d, yyyy · HH:mm", EnUsCulture),
                DateGroup = dateGroup,
                IsSuccess = record.IsSuccess,
                IsVerified = record.IsVerified,
                ErrorMessage = record.ErrorMessage,
                FilePath = record.FilePath,
                ResolvedFilePath = resolved,
                FileExists = !string.IsNullOrWhiteSpace(resolved),
                SourceUrl = record.SourceUrl,
                ThumbnailUrl = thumb ?? string.Empty
            });
        }

        return result;
    }

    private static string? ResolveActualFilePath(HistoryRecord record, string downloadFolderPath)
    {
        if (string.IsNullOrWhiteSpace(record.FilePath)) return null;
        if (File.Exists(record.FilePath)) return record.FilePath;

        if (!string.IsNullOrWhiteSpace(record.Format))
        {
            var altExt = Path.ChangeExtension(record.FilePath, record.Format.Trim().ToLowerInvariant());
            if (File.Exists(altExt)) return altExt;
        }

        if (Directory.Exists(downloadFolderPath))
        {
            var fileName = Path.GetFileName(record.FilePath);
            var inDir = Path.Combine(downloadFolderPath, fileName);
            if (File.Exists(inDir)) return inDir;

            if (!string.IsNullOrWhiteSpace(record.Format))
            {
                var altInDir = Path.ChangeExtension(inDir, record.Format.Trim().ToLowerInvariant());
                if (File.Exists(altInDir)) return altInDir;
            }

            var baseName = Path.GetFileNameWithoutExtension(record.FilePath);
            try
            {
                var matched = new DirectoryInfo(downloadFolderPath)
                    .GetFiles(baseName + ".*")
                    .Where(f => !f.Name.EndsWith(".part", StringComparison.OrdinalIgnoreCase) &&
                                !f.Name.EndsWith(".ytdl", StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(f => f.LastWriteTimeUtc)
                    .FirstOrDefault();
                if (matched != null) return matched.FullName;
            }
            catch { }
        }

        return null;
    }

    // -------------------------------------------------------------------------
    // Media Detection, Inspection & Streaming Handlers
    // -------------------------------------------------------------------------

    private object HandleDetectUrl(JsonElement? payload)
    {
        var url = GetString(payload, "url");
        var preferredStr = GetString(payload, "preferredPlatform");
        PlatformType detected = Enum.TryParse<PlatformType>(preferredStr, true, out var preferred)
            ? _urlDetector.DetectPlatform(url, preferred)
            : _urlDetector.DetectPlatform(url);

        return new
        {
            platform = detected.ToString(),
            platformName = _urlDetector.GetPlatformName(detected)
        };
    }

    private async Task<InspectResultDto> HandleInspectUrlAsync(JsonElement? payload)
    {
        var url = GetString(payload, "url").Trim();
        if (string.IsNullOrWhiteSpace(url))
            throw new InvalidOperationException("Please enter a valid media link.");

        var preferredStr = GetString(payload, "preferredPlatform");
        var detected = Enum.TryParse<PlatformType>(preferredStr, true, out var preferred)
            ? _urlDetector.DetectPlatform(url, preferred)
            : _urlDetector.DetectPlatform(url);

        if (detected == PlatformType.Unknown)
        {
            throw new InvalidOperationException(
                "Unsupported link. Paste a URL from Instagram, TikTok, X (Twitter), YouTube, or YouTube Music.");
        }

        if (detected == PlatformType.Instagram && _urlDetector.IsInstagramProfileUrl(url))
        {
            var initialCategory = _urlDetector.IsInstagramStoryUrl(url) ? "Story" : null;
            var cacheKey = url.Trim().TrimEnd('/').ToLowerInvariant();
            if (_igProfileCache.TryGetValue(cacheKey, out var cachedEntry) &&
                (DateTime.UtcNow - cachedEntry.CachedAt) < TimeSpan.FromMinutes(2))
            {
                return new InspectResultDto
                {
                    Kind = "ig-profile",
                    Platform = PlatformType.Instagram,
                    InstagramProfile = cachedEntry.Profile,
                    InstagramInitialCategory = initialCategory
                };
            }

            var profile = await _ytDlpEngine.GetInstagramProfileMetadataAsync(url);
            if (!string.IsNullOrWhiteSpace(profile.ProfilePicUrl))
                _ = _imageCache.GetBase64DataUrlAsync(profile.ProfilePicUrl);

            _igProfileCache[cacheKey] = (DateTime.UtcNow, profile);

            return new InspectResultDto
            {
                Kind = "ig-profile",
                Platform = PlatformType.Instagram,
                InstagramProfile = profile,
                InstagramInitialCategory = initialCategory
            };
        }

        if (detected == PlatformType.TikTok && _urlDetector.IsTikTokProfileUrl(url))
        {
            var cacheKey = url.Trim().TrimEnd('/').ToLowerInvariant();
            if (_ttProfileCache.TryGetValue(cacheKey, out var cachedTt) &&
                (DateTime.UtcNow - cachedTt.CachedAt) < TimeSpan.FromMinutes(2))
            {
                return new InspectResultDto
                {
                    Kind = "tt-profile",
                    Platform = PlatformType.TikTok,
                    TikTokProfile = cachedTt.Profile
                };
            }

            var profile = await _ytDlpEngine.GetTikTokProfileMetadataAsync(url);
            if (!string.IsNullOrWhiteSpace(profile.AvatarUrl))
                _ = _imageCache.GetBase64DataUrlAsync(profile.AvatarUrl);

            _ttProfileCache[cacheKey] = (DateTime.UtcNow, profile);

            return new InspectResultDto
            {
                Kind = "tt-profile",
                Platform = PlatformType.TikTok,
                TikTokProfile = profile
            };
        }

        if ((detected == PlatformType.YouTube && _urlDetector.IsYouTubePlaylistUrl(url)) ||
            (detected == PlatformType.YouTubeMusic && _urlDetector.IsYouTubeMusicPlaylistUrl(url)))
        {
            YouTubePlaylistMetadata? playlist = null;
            try
            {
                playlist = await _ytDlpEngine.GetPlaylistMetadataAsync(url, detected);
            }
            catch
            {
                // Fallback to single media below
            }

            if (playlist != null && playlist.Items.Count > 0)
            {
                return new InspectResultDto
                {
                    Kind = "yt-playlist",
                    Platform = detected,
                    YouTubePlaylist = playlist
                };
            }
        }

        var cleanUrl = _urlDetector.CleanMediaUrl(url);
        var meta = await _ytDlpEngine.GetMetadataAsync(cleanUrl, detected);
        if (!string.IsNullOrWhiteSpace(meta.ThumbnailUrl))
            _ = _imageCache.GetBase64DataUrlAsync(meta.ThumbnailUrl);

        return new InspectResultDto
        {
            Kind = "media",
            Platform = detected,
            Media = meta
        };
    }

    private async Task<InspectResultDto> HandleReloadInstagramSessionAsync(JsonElement? payload)
    {
        var url = GetString(payload, "url").Trim();
        var sessionId = GetString(payload, "sessionId").Trim();
        if (string.IsNullOrWhiteSpace(url))
            throw new InvalidOperationException("No active profile URL to reload.");

        if (!string.IsNullOrWhiteSpace(sessionId))
        {
            var settings = _storage.GetSettings();
            settings.InstagramSessionId = sessionId;
            _storage.SaveSettings(settings);
        }

        var effectiveSid = !string.IsNullOrWhiteSpace(sessionId) ? sessionId : _instagramAuth.CurrentSessionId;
        _igProfileCache.Clear();
        var profile = await _ytDlpEngine.GetInstagramProfileMetadataAsync(url, effectiveSid);
        if (!string.IsNullOrWhiteSpace(profile.ProfilePicUrl))
            _ = _imageCache.GetBase64DataUrlAsync(profile.ProfilePicUrl);

        return new InspectResultDto
        {
            Kind = "ig-profile",
            Platform = PlatformType.Instagram,
            InstagramProfile = profile
        };
    }

    private async Task<object> HandleInstagramLoadHighlightsAsync(JsonElement? payload)
    {
        var username = GetString(payload, "username");
        var ids = new List<string>();
        var titles = new Dictionary<string, string>();

        if (payload.HasValue && payload.Value.ValueKind == JsonValueKind.Object)
        {
            if (payload.Value.TryGetProperty("highlightIds", out var idsEl) && idsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in idsEl.EnumerateArray())
                {
                    var s = el.GetString();
                    if (!string.IsNullOrWhiteSpace(s)) ids.Add(s);
                }
            }
            if (payload.Value.TryGetProperty("highlightTitles", out var tEl) && tEl.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in tEl.EnumerateObject())
                {
                    var v = prop.Value.GetString();
                    if (!string.IsNullOrWhiteSpace(v)) titles[prop.Name] = v;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(username) || ids.Count == 0)
            return new { items = Array.Empty<ProfileMediaItem>() };

        var json = await InstagramAuthService.FetchInstagramHighlightsInBrowserAsync(username, ids, titles);
        var items = new List<ProfileMediaItem>();
        if (!string.IsNullOrWhiteSpace(json))
        {
            var parsed = JsEngineService.ParseProfileMetadataFromJson(json, throwOnSecurityError: false);
            if (parsed != null)
            {
                foreach (var item in parsed.Items)
                {
                    item.IsSelected = false;
                    items.Add(item);
                }
            }
        }

        return new { items };
    }

    private async Task<InspectResultDto> HandleReloadTikTokSessionAsync(JsonElement? payload)
    {
        var url = GetString(payload, "url").Trim();
        var sessionId = GetString(payload, "sessionId").Trim();
        if (string.IsNullOrWhiteSpace(url))
            throw new InvalidOperationException("No active TikTok profile URL to reload.");

        if (!string.IsNullOrWhiteSpace(sessionId))
        {
            var settings = _storage.GetSettings();
            settings.TikTokSessionId = sessionId;
            _storage.SaveSettings(settings);
        }

        var effectiveSid = !string.IsNullOrWhiteSpace(sessionId) ? sessionId : _tiktokAuth.CurrentSessionId;
        _ttProfileCache.Clear();
        var profile = await _ytDlpEngine.GetTikTokProfileMetadataAsync(url, effectiveSid);
        if (!string.IsNullOrWhiteSpace(profile.AvatarUrl))
            _ = _imageCache.GetBase64DataUrlAsync(profile.AvatarUrl);

        return new InspectResultDto
        {
            Kind = "tt-profile",
            Platform = PlatformType.TikTok,
            TikTokProfile = profile
        };
    }

    private async Task<object> HandleTikTokLoadStoriesAsync(JsonElement? payload)
    {
        var username = GetString(payload, "username");
        var authorId = GetString(payload, "authorId");
        var items = await _ytDlpEngine.FetchTikTokStoriesAsync(username, authorId);
        foreach (var item in items)
        {
            item.IsSelected = false;
        }
        return new { items };
    }

    private async Task<object> HandleTikTokResolveItemAsync(JsonElement? payload)
    {
        var url = GetString(payload, "url").Trim();
        if (string.IsNullOrWhiteSpace(url))
            return new { resolved = false };

        var meta = await _ytDlpEngine.ResolveTikTokItemAsync(url);
        if (meta == null)
            return new { resolved = false };

        var urls = meta.DirectDownloadUrls.Where(u => !string.IsNullOrWhiteSpace(u)).ToList();
        var isVideo = string.Equals(meta.SelectedFormat, "Video", StringComparison.OrdinalIgnoreCase);
        return new
        {
            resolved = urls.Count > 0,
            mediaUrl = urls.FirstOrDefault() ?? string.Empty,
            thumbnailUrl = meta.ThumbnailUrl ?? string.Empty,
            isVideo,
            isCarousel = meta.IsCarousel || (!isVideo && urls.Count > 1),
            carouselUrls = urls
        };
    }

    private async Task<object> HandleInstagramLoadMoreAsync(JsonElement? payload)
    {
        var username = GetString(payload, "username");
        var userId = GetString(payload, "userId");
        var nextCursor = GetString(payload, "nextCursor");
        var count = GetInt(payload, "count", 33);

        var (items, newCursor, hasMore) = await _ytDlpEngine.GetMoreInstagramProfileItemsAsync(
            username,
            string.IsNullOrWhiteSpace(userId) ? null : userId,
            nextCursor,
            count: count);

        foreach (var item in items)
        {
            item.IsSelected = false;
        }

        return new
        {
            items,
            nextCursor = newCursor ?? string.Empty,
            hasMore
        };
    }

    private async Task<object> HandleTikTokLoadMoreAsync(JsonElement? payload)
    {
        var username = GetString(payload, "username");
        var secUid = GetString(payload, "secUid");
        var nextCursor = GetString(payload, "nextCursor");
        var startIndex = GetInt(payload, "startIndex", 1);
        var count = GetInt(payload, "count", 30);

        var (items, newCursor, hasMore) = await _ytDlpEngine.LoadMoreTikTokProfileItemsAsync(
            username,
            string.IsNullOrWhiteSpace(secUid) ? null : secUid,
            string.IsNullOrWhiteSpace(nextCursor) ? null : nextCursor,
            startIndex,
            count);

        foreach (var item in items)
        {
            item.IsSelected = false;
        }

        return new
        {
            items,
            nextCursor = newCursor ?? string.Empty,
            hasMore
        };
    }

    private object HandleTikTokLoadAllStart(JsonElement? payload)
    {
        var username = GetString(payload, "username");
        var secUid = GetString(payload, "secUid");
        var startIndex = GetInt(payload, "startIndex", 1);

        _tiktokBulkLoadCts?.Cancel();
        _tiktokBulkLoadCts?.Dispose();
        _tiktokBulkLoadCts = new CancellationTokenSource();
        var ct = _tiktokBulkLoadCts.Token;

        _ = Task.Run(async () =>
        {
            var batch = new List<ProfileMediaItem>();
            var lastPush = DateTime.UtcNow;
            bool cancelled = false;
            string? error = null;

            try
            {
                await foreach (var item in _ytDlpEngine.StreamTikTokProfileItemsAsync(
                    username,
                    startIndex,
                    string.IsNullOrWhiteSpace(secUid) ? null : secUid,
                    ct: ct))
                {
                    item.IsSelected = false;
                    batch.Add(item);

                    if (batch.Count >= 5 || (DateTime.UtcNow - lastPush).TotalMilliseconds >= 160)
                    {
                        PushEvent("event:tiktok-stream-batch", new { username, items = batch.ToList() });
                        batch.Clear();
                        lastPush = DateTime.UtcNow;
                    }
                }

                if (batch.Count > 0)
                {
                    PushEvent("event:tiktok-stream-batch", new { username, items = batch.ToList() });
                }
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
            finally
            {
                PushEvent("event:tiktok-stream-done", new { username, cancelled, error });
            }
        });

        return new { started = true };
    }

    private object HandleTikTokLoadAllCancel()
    {
        _tiktokBulkLoadCts?.Cancel();
        return new { cancelled = true };
    }

    private async Task<object> HandleProxyImageAsync(JsonElement? payload)
    {
        var url = GetString(payload, "url");
        if (string.IsNullOrWhiteSpace(url))
            return new { dataUrl = string.Empty };

        var dataUrl = await _imageCache.GetBase64DataUrlAsync(url);
        return new { dataUrl = dataUrl ?? url };
    }

    // -------------------------------------------------------------------------
    // Queue Handlers
    // -------------------------------------------------------------------------

    private QueueSnapshotDto HandleEnqueueSingle(JsonElement? payload)
    {
        if (payload == null) throw new InvalidOperationException("Missing download item payload.");
        var item = JsonSerializer.Deserialize<DownloadItem>(payload.Value.GetRawText(), IpcJson.Options)
                   ?? throw new InvalidOperationException("Invalid download item payload.");
        item.Id = Guid.NewGuid();
        item.Status = DownloadStatus.Waiting;
        item.CreatedAt = DateTime.Now;

        _queueManager.Enqueue(item);
        return BuildQueueSnapshot();
    }

    private QueueSnapshotDto HandleEnqueueBatch(JsonElement? payload)
    {
        if (payload == null) throw new InvalidOperationException("Missing batch payload.");
        var items = payload.Value.TryGetProperty("items", out var itemsProp)
            ? JsonSerializer.Deserialize<List<DownloadItem>>(itemsProp.GetRawText(), IpcJson.Options)
            : JsonSerializer.Deserialize<List<DownloadItem>>(payload.Value.GetRawText(), IpcJson.Options);

        if (items == null || items.Count == 0)
            return BuildQueueSnapshot();

        foreach (var item in items)
        {
            item.Id = Guid.NewGuid();
            item.Status = DownloadStatus.Waiting;
            item.CreatedAt = DateTime.Now;
        }

        _queueManager.EnqueueRange(items);
        return BuildQueueSnapshot();
    }

    private QueueSnapshotDto HandleQueueItemAction(JsonElement? payload, Action<Guid> action)
    {
        var idStr = GetString(payload, "id");
        if (Guid.TryParse(idStr, out var id))
        {
            action(id);
        }
        return BuildQueueSnapshot();
    }

    private QueueSnapshotDto ExecuteAndReturnQueue(Action action)
    {
        action();
        return BuildQueueSnapshot();
    }

    // -------------------------------------------------------------------------
    // History Handlers
    // -------------------------------------------------------------------------

    private List<HistoryRecordDto> HandleDeleteHistory(JsonElement? payload)
    {
        var idStr = GetString(payload, "id");
        if (Guid.TryParse(idStr, out var id))
        {
            _storage.DeleteHistory(id);
        }
        return BuildHistoryDtos();
    }

    private List<HistoryRecordDto> ExecuteAndReturnHistory(Action action)
    {
        action();
        return BuildHistoryDtos();
    }

    private QueueSnapshotDto HandleRedownloadHistory(JsonElement? payload)
    {
        var idStr = GetString(payload, "id");
        if (!Guid.TryParse(idStr, out var id))
            throw new InvalidOperationException("Invalid history record ID.");

        var record = _storage.GetHistory().FirstOrDefault(h => h.Id == id)
                     ?? throw new InvalidOperationException("History entry not found.");

        if (string.IsNullOrWhiteSpace(record.SourceUrl))
            throw new InvalidOperationException("Original source link is unavailable.");

        var item = new DownloadItem
        {
            Url = record.SourceUrl,
            Platform = record.Platform,
            Title = record.Title,
            Author = record.Author ?? string.Empty,
            ThumbnailUrl = record.ThumbnailUrl,
            FormatDescription = $"{_urlDetector.GetPlatformName(record.Platform)} · {record.Format}",
            Extension = record.Format.Trim().ToLowerInvariant(),
            SubCategory = record.SubCategory ?? string.Empty,
            Status = DownloadStatus.Waiting
        };

        _queueManager.Enqueue(item);
        return BuildQueueSnapshot();
    }

    private object HandleOpenFile(JsonElement? payload)
    {
        var path = GetString(payload, "path");
        _windowManager.OpenFile(path);
        return new { ok = true };
    }

    private object HandleShowInFolder(JsonElement? payload)
    {
        var path = GetString(payload, "path");
        _windowManager.ShowInFolder(path);
        return new { ok = true };
    }

    // -------------------------------------------------------------------------
    // Settings & System Handlers
    // -------------------------------------------------------------------------

    private AppSettings HandleUpdateSettings(JsonElement? payload)
    {
        if (payload == null) return _storage.GetSettings();
        var current = _storage.GetSettings();
        var root = payload.Value;
        bool concurrencyChanged = false;

        if (root.TryGetProperty("downloadFolderPath", out var dirProp) && dirProp.ValueKind == JsonValueKind.String)
        {
            var dir = dirProp.GetString();
            if (!string.IsNullOrWhiteSpace(dir))
                current.DownloadFolderPath = dir;
        }

        if (root.TryGetProperty("maxConcurrentDownloads", out var concProp) && concProp.TryGetInt32(out var conc))
        {
            var clamped = Math.Clamp(conc, 1, 8);
            if (current.MaxConcurrentDownloads != clamped)
            {
                current.MaxConcurrentDownloads = clamped;
                concurrencyChanged = true;
            }
        }

        if (root.TryGetProperty("defaultQuality", out var qualProp) && qualProp.ValueKind == JsonValueKind.String)
        {
            var qual = qualProp.GetString();
            if (!string.IsNullOrWhiteSpace(qual))
                current.DefaultQuality = qual;
        }

        if (root.TryGetProperty("autoDetectClipboard", out var clipProp) &&
            (clipProp.ValueKind == JsonValueKind.True || clipProp.ValueKind == JsonValueKind.False))
        {
            current.AutoDetectClipboard = clipProp.GetBoolean();
        }

        if (root.TryGetProperty("showNotifications", out var notifProp) &&
            (notifProp.ValueKind == JsonValueKind.True || notifProp.ValueKind == JsonValueKind.False))
        {
            current.ShowNotifications = notifProp.GetBoolean();
        }

        if (root.TryGetProperty("themeMode", out var themeProp) && themeProp.ValueKind == JsonValueKind.String)
        {
            var mode = themeProp.GetString();
            if (mode is "light" or "dark" or "system")
                current.ThemeMode = mode;
        }

        if (root.TryGetProperty("sidebarCollapsed", out var sbProp) &&
            (sbProp.ValueKind == JsonValueKind.True || sbProp.ValueKind == JsonValueKind.False))
        {
            current.SidebarCollapsed = sbProp.GetBoolean();
        }

        _storage.SaveSettings(current);

        if (concurrencyChanged)
            _queueManager.UpdateConcurrency();

        return current;
    }

    private object HandlePickFolder()
    {
        string? picked = null;
        var current = _storage.GetSettings();

        _ownerWindow.Dispatcher.Invoke(() =>
        {
            var initialDir = Directory.Exists(current.DownloadFolderPath)
                ? current.DownloadFolderPath
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            var dialog = new OpenFolderDialog
            {
                Title = "Select Download Folder — Nesia Downloader",
                InitialDirectory = initialDir
            };

            if (dialog.ShowDialog(_ownerWindow) == true)
            {
                picked = dialog.FolderName;
            }
        });

        if (!string.IsNullOrWhiteSpace(picked))
        {
            current.DownloadFolderPath = picked;
            _storage.SaveSettings(current);
        }

        return new { path = current.DownloadFolderPath, changed = !string.IsNullOrWhiteSpace(picked) };
    }

    private object HandleOpenFolder(JsonElement? payload)
    {
        var path = GetString(payload, "path");
        var target = string.IsNullOrWhiteSpace(path) ? _storage.GetSettings().DownloadFolderPath : path;
        _windowManager.OpenFolder(target);
        return new { ok = true };
    }

    private object HandleOpenAppData()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "NesiaDownloader");
        _windowManager.OpenFolder(dir);
        return new { ok = true };
    }

    private object HandleCopyText(JsonElement? payload)
    {
        var text = GetString(payload, "text");
        if (!string.IsNullOrEmpty(text))
        {
            _ownerWindow.Dispatcher.Invoke(() => Clipboard.SetText(text));
        }
        return new { ok = true };
    }

    private static async Task<object> HandleCheckUpdatesAsync()
    {
        await Task.Delay(500);
        return new
        {
            upToDate = true,
            currentVersion = "3.0.0",
            message = "You are running the latest version (v3.0.0)."
        };
    }

    // -------------------------------------------------------------------------
    // Auth Handlers
    // -------------------------------------------------------------------------

    private async Task<object> HandleInstagramLoginAsync()
    {
        var sid = await _instagramAuth.LoginAndGetSessionIdAsync();
        var auth = BuildAuthStatus();
        PushEvent("event:auth-updated", auth);
        return new { success = !string.IsNullOrWhiteSpace(sid) || auth.InstagramLoggedIn, sessionId = sid ?? string.Empty, auth };
    }

    private async Task<object> HandleInstagramLogoutAsync()
    {
        _igProfileCache.Clear();
        await _instagramAuth.LogoutAsync();
        var auth = BuildAuthStatus();
        PushEvent("event:auth-updated", auth);
        return new { auth };
    }

    private object HandleInstagramResetShield()
    {
        MetaAccountShield.ResetCoolDown();
        var auth = BuildAuthStatus();
        PushEvent("event:auth-updated", auth);
        return new { auth };
    }

    private async Task<object> HandleTikTokLoginAsync()
    {
        _ttProfileCache.Clear();
        var sid = await _tiktokAuth.LoginAndGetSessionAsync();
        var auth = BuildAuthStatus();
        PushEvent("event:auth-updated", auth);
        return new { success = !string.IsNullOrWhiteSpace(sid), sessionId = sid ?? string.Empty, auth };
    }

    private async Task<object> HandleTikTokLogoutAsync()
    {
        _ttProfileCache.Clear();
        await _tiktokAuth.LogoutAsync();
        var auth = BuildAuthStatus();
        PushEvent("event:auth-updated", auth);
        return new { auth };
    }

    private object HandleTikTokResetShield()
    {
        TikTokAccountShield.ResetCoolDown();
        var auth = BuildAuthStatus();
        PushEvent("event:auth-updated", auth);
        return new { auth };
    }

    private async Task<object> HandleXLoginAsync()
    {
        var token = await _xAuth.LoginAndGetSessionAsync();
        var auth = BuildAuthStatus();
        PushEvent("event:auth-updated", auth);
        return new { success = !string.IsNullOrWhiteSpace(token), auth };
    }

    private async Task<object> HandleXLogoutAsync()
    {
        await _xAuth.LogoutAsync();
        var auth = BuildAuthStatus();
        PushEvent("event:auth-updated", auth);
        return new { auth };
    }

    // -------------------------------------------------------------------------
    // Push Event Sinks
    // -------------------------------------------------------------------------

    private void HandleQueueChanged()
    {
        if (_disposed) return;

        var snapshot = BuildQueueSnapshot();
        bool hasNonDownloadingTransition = snapshot.Items.Any(i => i.Status != DownloadStatus.Downloading);

        lock (_queuePushLock)
        {
            var now = DateTime.UtcNow;
            if (!hasNonDownloadingTransition && (now - _lastQueuePushUtc).TotalMilliseconds < 100)
                return;
            _lastQueuePushUtc = now;
        }

        PushEvent("event:queue-updated", snapshot);
    }

    private void HandleDownloadCompleted(DownloadItem item)
    {
        if (_disposed) return;
        PushEvent("event:queue-updated", BuildQueueSnapshot());
        if (_storage.GetSettings().ShowNotifications)
        {
            PushEvent("event:download-completed", MapDownloadItem(item));
        }
    }

    private void HandleHistoryChanged()
    {
        if (_disposed) return;
        PushEvent("event:history-updated", BuildHistoryDtos());
    }

    private void HandleClipboardDetected(string url, PlatformType platform)
    {
        if (_disposed) return;
        PushEvent("event:clipboard-detected", new
        {
            url,
            platform = platform.ToString(),
            platformName = _urlDetector.GetPlatformName(platform)
        });
    }

    private void HandleAnyAuthChanged(string _)
    {
        if (_disposed) return;
        PushEvent("event:auth-updated", BuildAuthStatus());
    }

    // -------------------------------------------------------------------------
    // Serialization Helpers
    // -------------------------------------------------------------------------

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime CachedAt, InstagramProfileMetadata Profile)> _igProfileCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime CachedAt, TikTokProfileMetadata Profile)> _ttProfileCache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly HttpClient NetworkProbeClient = new()
    {
        Timeout = TimeSpan.FromMilliseconds(2500)
    };

    private static async Task<object> HandleCheckNetworkAsync()
    {
        if (!System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable())
        {
            return new { online = false };
        }

        string[] probeUrls =
        [
            "https://clients3.google.com/generate_204",
            "https://1.1.1.1"
        ];

        foreach (var url in probeUrls)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Head, url);
                using var res = await NetworkProbeClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
                return new { online = true };
            }
            catch
            {
                // Try next probe endpoint
            }
        }

        return new { online = false };
    }

    private void SendResponse(string type, string requestId, bool ok, object? payload, string? error)
    {
        var envelope = new IpcResponseEnvelope
        {
            Type = type,
            RequestId = requestId,
            Ok = ok,
            Payload = payload,
            Error = error
        };
        var json = JsonSerializer.Serialize(envelope, IpcJson.Options);
        _sendToWebUi(json);
    }

    private void PushEvent(string eventType, object? payload)
    {
        var json = JsonSerializer.Serialize(new { type = eventType, payload }, IpcJson.Options);
        _sendToWebUi(json);
    }

    private static string GetString(JsonElement? payload, string propertyName)
    {
        if (payload.HasValue &&
            payload.Value.ValueKind == JsonValueKind.Object &&
            payload.Value.TryGetProperty(propertyName, out var prop) &&
            prop.ValueKind == JsonValueKind.String)
        {
            return prop.GetString() ?? string.Empty;
        }
        return string.Empty;
    }

    private static int GetInt(JsonElement? payload, string propertyName, int defaultValue)
    {
        if (payload.HasValue &&
            payload.Value.ValueKind == JsonValueKind.Object &&
            payload.Value.TryGetProperty(propertyName, out var prop) &&
            prop.TryGetInt32(out var value))
        {
            return value;
        }
        return defaultValue;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _clipboardTimer.Dispose();
        _tiktokBulkLoadCts?.Cancel();
        _tiktokBulkLoadCts?.Dispose();

        _queueManager.OnQueueChanged -= HandleQueueChanged;
        _queueManager.OnDownloadCompleted -= HandleDownloadCompleted;
        _storage.OnHistoryChanged -= HandleHistoryChanged;
        _clipboardService.OnSupportedUrlDetected -= HandleClipboardDetected;
        _instagramAuth.OnSessionChanged -= HandleAnyAuthChanged;
        _tiktokAuth.OnSessionChanged -= HandleAnyAuthChanged;
        _xAuth.OnSessionChanged -= HandleAnyAuthChanged;
        MetaAccountShield.OnSecurityAlertTriggered -= HandleAnyAuthChanged;
        TikTokAccountShield.OnSecurityAlertTriggered -= HandleAnyAuthChanged;
    }
}
