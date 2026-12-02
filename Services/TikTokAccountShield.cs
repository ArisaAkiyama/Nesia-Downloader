using System;
using System.Threading;
using System.Threading.Tasks;

namespace NesiaDownloader.Services;

/// <summary>
/// Account protection and safe anti-detection circuit breaker for TikTok.
/// Automatically halts automated requests when rate limits (HTTP 429) or
/// verification/captcha signals are detected, protecting the user's account.
/// </summary>
public static class TikTokAccountShield
{
    private static readonly object _lock = new();
    private static DateTime _coolDownUntil = DateTime.MinValue;
    private static string? _lastCoolDownReason;
    private static int _consecutive429Count = 0;

    public static bool BypassDelayForTesting { get; set; } = false;

    public static event Action<string>? OnSecurityAlertTriggered;

    public static bool IsUnderCoolDown()
    {
        lock (_lock)
        {
            return DateTime.UtcNow < _coolDownUntil;
        }
    }

    public static int GetRemainingCoolDownMinutes()
    {
        lock (_lock)
        {
            if (DateTime.UtcNow >= _coolDownUntil) return 0;
            return (int)Math.Ceiling((_coolDownUntil - DateTime.UtcNow).TotalMinutes);
        }
    }

    public static string? GetLastCoolDownReason()
    {
        lock (_lock)
        {
            return _lastCoolDownReason;
        }
    }

    public static void ResetCoolDown()
    {
        lock (_lock)
        {
            _coolDownUntil = DateTime.MinValue;
            _lastCoolDownReason = null;
            _consecutive429Count = 0;
        }
    }

    public static void TripCircuitBreaker(string reason, int hours = 1)
    {
        lock (_lock)
        {
            _coolDownUntil = DateTime.UtcNow.AddHours(hours);
            _lastCoolDownReason = reason;
        }

        Console.WriteLine($"[TikTokAccountShield] CIRCUIT BREAKER TRIGGERED: {reason}. Cooldown for {hours} hour(s).");
        try
        {
            OnSecurityAlertTriggered?.Invoke(reason);
        }
        catch { }
    }

    public static void InspectResponse(int statusCode, string? responseBody, string? url = null)
    {
        var body = (responseBody ?? string.Empty).TrimStart();
        var isJson = body.StartsWith('{');

        var isDanger = false;
        var reason = string.Empty;

        if (statusCode == 429)
        {
            int count;
            lock (_lock)
            {
                _consecutive429Count++;
                count = _consecutive429Count;
            }

            if (count >= 3)
            {
                isDanger = true;
                reason = "Consecutive HTTP 429 (Too Many Requests) detected from TikTok. Requests paused automatically for safety.";
            }
        }
        else if (isJson && (
            body.Contains("\"verify_check\"", StringComparison.OrdinalIgnoreCase) ||
            body.Contains("\"statusCode\":10000", StringComparison.OrdinalIgnoreCase) ||
            body.Contains("\"status_code\":10000", StringComparison.OrdinalIgnoreCase) ||
            body.Contains("\"statusCode\": 10000", StringComparison.OrdinalIgnoreCase) ||
            body.Contains("\"status_code\": 10000", StringComparison.OrdinalIgnoreCase)))
        {
            isDanger = true;
            reason = "TikTok requested captcha or security verification. Open Settings -> Accounts to verify.";
        }
        else if (isJson && (
            body.Contains("\"statusCode\":2483", StringComparison.OrdinalIgnoreCase) ||
            body.Contains("\"status_code\":2483", StringComparison.OrdinalIgnoreCase) ||
            body.Contains("\"statusCode\":10202", StringComparison.OrdinalIgnoreCase) ||
            body.Contains("\"status_code\":10202", StringComparison.OrdinalIgnoreCase)))
        {
            isDanger = true;
            reason = "TikTok temporarily restricted this session or account. Open Settings -> Accounts to verify.";
        }
        else if (!isJson && body.Contains("tiktok-verify-page", StringComparison.OrdinalIgnoreCase))
        {
            isDanger = true;
            reason = "TikTok verification challenge page detected. Requests paused automatically for safety.";
        }
        else if (statusCode is >= 200 and < 300)
        {
            lock (_lock)
            {
                _consecutive429Count = 0;
            }
        }

        if (isDanger)
        {
            TripCircuitBreaker(reason, hours: 1);
            throw new InvalidOperationException($"[TikTok Account Shield] {reason}");
        }
    }

    public static async Task SafeRandomDelayAsync(CancellationToken ct = default)
    {
        if (BypassDelayForTesting) return;

        int delayMs = Random.Shared.Next(1200, 2600);
        await Task.Delay(delayMs, ct);
    }
}
