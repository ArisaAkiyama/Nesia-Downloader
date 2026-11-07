using System;
using System.Threading;
using System.Threading.Tasks;

namespace NesiaDownloader.Services;

/// <summary>
/// Sistem proteksi akun dan anti-deteksi cerdas untuk Instagram dan platform Meta.
/// Menghentikan aktivitas otomatis secara darurat (Circuit Breaker) jika mendeteksi sinyal
/// pembatasan awal (429, checkpoint_required, feedback_required) sebelum Meta menjatuhkan sanksi/banned.
/// </summary>
public static class MetaAccountShield
{
    private static readonly object _lock = new();
    private static DateTime _coolDownUntil = DateTime.MinValue;
    private static string? _lastCoolDownReason;
    private static int _consecutive429Count = 0;

    /// <summary>
    /// Digunakan pada unit testing agar eksekusi test berjalan cepat tanpa jeda buatan.
    /// </summary>
    public static bool BypassDelayForTesting { get; set; } = false;

    /// <summary>
    /// Event yang dipicu saat Circuit Breaker aktif untuk memberikan peringatan aman di UI.
    /// </summary>
    public static event Action<string>? OnSecurityAlertTriggered;

    /// <summary>
    /// Mengecek apakah akun sedang dalam masa istirahat darurat (Cool Down).
    /// </summary>
    public static bool IsUnderCoolDown()
    {
        lock (_lock)
        {
            return DateTime.UtcNow < _coolDownUntil;
        }
    }

    /// <summary>
    /// Mengambil sisa waktu istirahat darurat dalam menit.
    /// </summary>
    public static int GetRemainingCoolDownMinutes()
    {
        lock (_lock)
        {
            if (DateTime.UtcNow >= _coolDownUntil) return 0;
            return (int)Math.Ceiling((_coolDownUntil - DateTime.UtcNow).TotalMinutes);
        }
    }

    /// <summary>
    /// Mengambil alasan penonaktifan darurat terakhir.
    /// </summary>
    public static string? GetLastCoolDownReason()
    {
        lock (_lock)
        {
            return _lastCoolDownReason;
        }
    }

    /// <summary>
    /// Memaksa reset cool down jika pengguna yakin akun sudah aman.
    /// </summary>
    public static void ResetCoolDown()
    {
        lock (_lock)
        {
            _coolDownUntil = DateTime.MinValue;
            _lastCoolDownReason = null;
            _consecutive429Count = 0;
        }
    }

    /// <summary>
    /// Memicu Circuit Breaker secara langsung untuk melindungi akun.
    /// </summary>
    public static void TripCircuitBreaker(string reason, int hours = 2)
    {
        lock (_lock)
        {
            _coolDownUntil = DateTime.UtcNow.AddHours(hours);
            _lastCoolDownReason = reason;
        }

        Console.WriteLine($"[MetaAccountShield] CIRCUIT BREAKER TRIGGERED: {reason}. Cooldown for {hours} hours.");
        try
        {
            OnSecurityAlertTriggered?.Invoke(reason);
        }
        catch { }
    }

    /// <summary>
    /// Memeriksa respons dari server Instagram/Meta untuk mendeteksi sinyal pembatasan awal.
    /// Jika ditemukan sinyal bahaya, circuit breaker langsung diaktifkan.
    /// </summary>
    public static void InspectResponse(int statusCode, string? responseBody, string? url = null)
    {
        var body = (responseBody ?? string.Empty).TrimStart();
        var isJson = body.StartsWith('{');

        // Abaikan 429 dari endpoint lawas web_profile_info atau halaman HTML "Page Not Found"
        if (statusCode == 429 && (
            (url != null && url.Contains("web_profile_info", StringComparison.OrdinalIgnoreCase)) ||
            body.Contains("Page Not Found", StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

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
                reason = "Terdeteksi HTTP 429 (Too Many Requests) beruntun dari Instagram. Frekuensi permintaan terlalu cepat.";
            }
        }
        else if (isJson && body.Contains("checkpoint_required", StringComparison.OrdinalIgnoreCase))
        {
            isDanger = true;
            reason = "Instagram meminta verifikasi keamanan (checkpoint_required).";
        }
        else if (isJson && body.Contains("feedback_required", StringComparison.OrdinalIgnoreCase))
        {
            isDanger = true;
            reason = "Instagram membatasi tindakan sementara (feedback_required).";
        }
        else if (isJson && body.Contains("rate_limit_error", StringComparison.OrdinalIgnoreCase))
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
                reason = "Batas kuota API Instagram terlampaui (rate_limit_error).";
            }
        }
        else if (isJson && body.Contains("sights_challenge", StringComparison.OrdinalIgnoreCase))
        {
            isDanger = true;
            reason = "Tantangan keamanan bot terdeteksi oleh Instagram.";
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
            TripCircuitBreaker(reason, hours: 2);
            throw new InvalidOperationException($"[Proteksi Akun Meta] {reason} Antrean diistirahatkan otomatis demi keamanan akun Anda.");
        }
    }

    /// <summary>
    /// Menghasilkan jeda acak manusiawi (Human Jitter) berbasis distribusi alami
    /// antara 3.500 ms hingga 7.000 ms agar pola permintaan tidak terbaca oleh AI Meta.
    /// </summary>
    public static async Task SafeRandomDelayAsync(CancellationToken ct = default)
    {
        if (BypassDelayForTesting) return;

        // Base delay 3.5 detik + variasi acak 0 - 3.5 detik
        int delayMs = Random.Shared.Next(3500, 7000);
        await Task.Delay(delayMs, ct);
    }
}
