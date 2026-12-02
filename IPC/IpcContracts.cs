using System.Text.Json;
using System.Text.Json.Serialization;
using NesiaDownloader.Models;

namespace NesiaDownloader.IPC;

public static class IpcJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };
}

public sealed class IpcRequestEnvelope
{
    public string Type { get; set; } = string.Empty;
    public string? RequestId { get; set; }
    public JsonElement? Payload { get; set; }
}

public sealed class IpcResponseEnvelope
{
    public string Type { get; set; } = string.Empty;
    public string? RequestId { get; set; }
    public bool Ok { get; set; } = true;
    public object? Payload { get; set; }
    public string? Error { get; set; }
}

public sealed class AuthStatusDto
{
    public bool InstagramLoggedIn { get; set; }
    public bool TikTokLoggedIn { get; set; }
    public bool XLoggedIn { get; set; }
    public string? XUsername { get; set; }
    public bool MetaShieldCooldown { get; set; }
    public int MetaShieldRemainingMinutes { get; set; }
    public string? MetaShieldReason { get; set; }
    public bool TikTokShieldCooldown { get; set; }
    public int TikTokShieldRemainingMinutes { get; set; }
    public string? TikTokShieldReason { get; set; }
}

public sealed class SystemInfoDto
{
    public string AppVersion { get; set; } = "3.0.0";
    public string RuntimeFramework { get; set; } = string.Empty;
    public string OsDescription { get; set; } = string.Empty;
    public string Architecture { get; set; } = string.Empty;
    public string DataDirectory { get; set; } = string.Empty;
}

public sealed class HistoryRecordDto
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Author { get; set; }
    public string? SubCategory { get; set; }
    public PlatformType Platform { get; set; }
    public string Format { get; set; } = "MP4";
    public string FileSize { get; set; } = string.Empty;
    public DateTime Timestamp { get; set; }
    public string RelativeTime { get; set; } = string.Empty;
    public string FormattedDate { get; set; } = string.Empty;
    public string DateGroup { get; set; } = string.Empty;
    public bool IsSuccess { get; set; }
    public bool IsVerified { get; set; }
    public string? ErrorMessage { get; set; }
    public string? FilePath { get; set; }
    public string? ResolvedFilePath { get; set; }
    public bool FileExists { get; set; }
    public string SourceUrl { get; set; } = string.Empty;
    public string ThumbnailUrl { get; set; } = string.Empty;
}

public sealed class DownloadItemDto
{
    public Guid Id { get; set; }
    public string Url { get; set; } = string.Empty;
    public PlatformType Platform { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string ThumbnailUrl { get; set; } = string.Empty;
    public string FormatDescription { get; set; } = string.Empty;
    public string Extension { get; set; } = "mp4";
    public double ProgressPercentage { get; set; }
    public string SpeedText { get; set; } = string.Empty;
    public string EtaText { get; set; } = "--";
    public string TotalSizeText { get; set; } = "--";
    public DownloadStatus Status { get; set; }
    public string? ErrorMessage { get; set; }
    public string? OutputFilePath { get; set; }
    public bool IsVerified { get; set; }
    public string? VerifiedSizeText { get; set; }
}

public sealed class QueueSnapshotDto
{
    public List<DownloadItemDto> Items { get; set; } = [];
    public int ActiveCount { get; set; }
}

public sealed class InspectResultDto
{
    public string Kind { get; set; } = "media"; // "media" | "ig-profile" | "tt-profile" | "yt-playlist"
    public PlatformType Platform { get; set; }
    public MediaMetadata? Media { get; set; }
    public InstagramProfileMetadata? InstagramProfile { get; set; }
    public string? InstagramInitialCategory { get; set; }
    public TikTokProfileMetadata? TikTokProfile { get; set; }
    public YouTubePlaylistMetadata? YouTubePlaylist { get; set; }
}

public sealed class BootstrapPayloadDto
{
    public AppSettings Settings { get; set; } = new();
    public QueueSnapshotDto Queue { get; set; } = new();
    public List<HistoryRecordDto> History { get; set; } = [];
    public AuthStatusDto Auth { get; set; } = new();
    public SystemInfoDto SystemInfo { get; set; } = new();
}
