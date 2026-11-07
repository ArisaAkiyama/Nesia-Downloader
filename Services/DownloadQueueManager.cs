using System.Collections.Concurrent;
using System.IO;
using NesiaDownloader.Models;

namespace NesiaDownloader.Services;

public interface IDownloadQueueManager
{
    event Action? OnQueueChanged;
    event Action<DownloadItem>? OnDownloadCompleted;
    IReadOnlyList<DownloadItem> GetItems();
    int GetActiveCount();
    void Enqueue(DownloadItem item);
    void EnqueueRange(IEnumerable<DownloadItem> items);
    void Pause(Guid id);
    void Resume(Guid id);
    void Cancel(Guid id);
    void PauseAll();
    void ResumeAll();
    void CancelAll();
    void ClearCompleted();
    void RetryFailed();
    void UpdateConcurrency();
}

public sealed class DownloadQueueManager : IDownloadQueueManager
{
    private readonly IYtDlpEngine _engine;
    private readonly IStorageService _storageService;
    private readonly IFileVerifierService _fileVerifier;
    private readonly List<DownloadItem> _items = [];
    private readonly object _lock = new();
    private readonly ConcurrentDictionary<Guid, long> _lastProgressUpdateMs = new();

    public event Action? OnQueueChanged;
    public event Action<DownloadItem>? OnDownloadCompleted;

    public DownloadQueueManager(
        IYtDlpEngine engine, 
        IStorageService storageService,
        IFileVerifierService? fileVerifier = null)
    {
        _engine = engine;
        _storageService = storageService;
        _fileVerifier = fileVerifier ?? new FileVerifierService();
    }

    public IReadOnlyList<DownloadItem> GetItems()
    {
        lock (_lock)
        {
            return [.. _items];
        }
    }

    public int GetActiveCount()
    {
        lock (_lock)
        {
            return _items.Count(i => i.Status == DownloadStatus.Downloading || i.Status == DownloadStatus.Waiting);
        }
    }

    public void Enqueue(DownloadItem item)
    {
        lock (_lock)
        {
            item.Status = DownloadStatus.Waiting;
            _items.Insert(0, item);
        }

        NotifyStateChanged();
        DispatchNext();
    }

    public void EnqueueRange(IEnumerable<DownloadItem> items)
    {
        var list = items.ToList();
        if (list.Count == 0) return;

        lock (_lock)
        {
            foreach (var item in list)
            {
                item.Status = DownloadStatus.Waiting;
                _items.Insert(0, item);
            }
        }

        NotifyStateChanged();
        DispatchNext();
    }

    public void Pause(Guid id)
    {
        lock (_lock)
        {
            var item = _items.FirstOrDefault(i => i.Id == id);
            if (item is not null)
            {
                if (item.Status == DownloadStatus.Downloading)
                {
                    item.Status = DownloadStatus.Paused;
                    item.Cts?.Cancel();
                }
                else if (item.Status == DownloadStatus.Waiting)
                {
                    item.Status = DownloadStatus.Paused;
                }
            }
        }
        NotifyStateChanged();
        DispatchNext();
    }

    public void Resume(Guid id)
    {
        lock (_lock)
        {
            var item = _items.FirstOrDefault(i => i.Id == id);
            if (item is not null && (item.Status == DownloadStatus.Paused || item.Status == DownloadStatus.Failed))
            {
                item.Status = DownloadStatus.Waiting;
                item.ErrorMessage = null;
            }
        }

        NotifyStateChanged();
        DispatchNext();
    }

    public void Cancel(Guid id)
    {
        lock (_lock)
        {
            var item = _items.FirstOrDefault(i => i.Id == id);
            if (item is not null)
            {
                item.Cts?.Cancel();
                _items.Remove(item);
                _lastProgressUpdateMs.TryRemove(id, out _);
            }
        }
        NotifyStateChanged();
        DispatchNext();
    }

    public void PauseAll()
    {
        lock (_lock)
        {
            foreach (var item in _items.Where(i => i.Status == DownloadStatus.Downloading || i.Status == DownloadStatus.Waiting))
            {
                item.Status = DownloadStatus.Paused;
                item.Cts?.Cancel();
            }
        }
        NotifyStateChanged();
        DispatchNext();
    }

    public void ResumeAll()
    {
        lock (_lock)
        {
            foreach (var item in _items.Where(i => i.Status == DownloadStatus.Paused || i.Status == DownloadStatus.Failed))
            {
                item.Status = DownloadStatus.Waiting;
                item.ErrorMessage = null;
            }
        }
        NotifyStateChanged();
        DispatchNext();
    }

    public void CancelAll()
    {
        lock (_lock)
        {
            foreach (var item in _items)
            {
                item.Cts?.Cancel();
            }
            _items.Clear();
            _lastProgressUpdateMs.Clear();
        }
        NotifyStateChanged();
        DispatchNext();
    }

    public void ClearCompleted()
    {
        lock (_lock)
        {
            var completedIds = _items.Where(i => i.Status == DownloadStatus.Completed).Select(i => i.Id).ToList();
            _items.RemoveAll(i => i.Status == DownloadStatus.Completed);
            foreach (var id in completedIds)
            {
                _lastProgressUpdateMs.TryRemove(id, out _);
            }
        }
        NotifyStateChanged();
    }

    public void RetryFailed()
    {
        lock (_lock)
        {
            foreach (var item in _items.Where(i => i.Status == DownloadStatus.Failed))
            {
                item.Status = DownloadStatus.Waiting;
                item.ErrorMessage = null;
            }
        }
        NotifyStateChanged();
        DispatchNext();
    }

    public void UpdateConcurrency()
    {
        DispatchNext();
    }

    private void DispatchNext()
    {
        List<DownloadItem> toStart = [];
        lock (_lock)
        {
            var maxConcurrent = Math.Clamp(_storageService.GetSettings().MaxConcurrentDownloads, 1, 8);
            var currentlyDownloading = _items.Count(i => i.Status == DownloadStatus.Downloading);
            var availableSlots = maxConcurrent - currentlyDownloading;

            if (availableSlots > 0)
            {
                // FIFO for waiting items: items inserted at 0, so older items are near the end
                var waitingItems = _items.Where(i => i.Status == DownloadStatus.Waiting)
                                         .Reverse()
                                         .Take(availableSlots)
                                         .ToList();

                foreach (var item in waitingItems)
                {
                    item.Status = DownloadStatus.Downloading;
                    toStart.Add(item);
                }
            }
        }

        if (toStart.Count > 0)
        {
            NotifyStateChanged();
            foreach (var item in toStart)
            {
                _ = ProcessDownloadItemAsync(item);
            }
        }
    }

    private async Task ProcessDownloadItemAsync(DownloadItem item)
    {
        item.Cts = new CancellationTokenSource();
        var ct = item.Cts.Token;

        try
        {
            if (ct.IsCancellationRequested) return;

            // Proteksi Akun Meta: Periksa apakah sistem keamanan sedang cooling down
            if (item.Platform == PlatformType.Instagram && MetaAccountShield.IsUnderCoolDown())
            {
                lock (_lock)
                {
                    item.Status = DownloadStatus.Paused;
                    item.ErrorMessage = $"[Proteksi Akun Meta] Unduhan dijeda otomatis ({MetaAccountShield.GetRemainingCoolDownMinutes()}m lagi) demi keselamatan akun. Alasan: {MetaAccountShield.GetLastCoolDownReason()}";
                }
                return;
            }

            // Human Jitter: Sisipkan jeda acak manusiawi sebelum mengunduh item Instagram berikutnya
            if (item.Platform == PlatformType.Instagram)
            {
                await MetaAccountShield.SafeRandomDelayAsync(ct);
            }

            var filePath = await _engine.DownloadAsync(item, (pct, speed, eta, total) =>
            {
                // Progress tidak boleh turun selama sesi unduhan aktif
                if (pct >= item.ProgressPercentage)
                {
                    item.ProgressPercentage = pct;
                }

                // Sanitasi: pastikan kolom speed hanya diisi angka kecepatan, bukan status koneksi
                if (!string.IsNullOrWhiteSpace(speed) && 
                    !speed.Contains("Menghubungkan", StringComparison.OrdinalIgnoreCase) && 
                    !speed.Contains("Mencoba", StringComparison.OrdinalIgnoreCase))
                {
                    item.SpeedText = speed;
                }

                if (!string.IsNullOrWhiteSpace(eta))
                {
                    item.EtaText = eta;
                }

                if (!string.IsNullOrWhiteSpace(total) && total != "--")
                {
                    item.TotalSizeText = total;
                }
                else if (string.IsNullOrWhiteSpace(item.TotalSizeText))
                {
                    item.TotalSizeText = "--";
                }

                // Throttling cerdas: maksimal notifikasi UI setiap 150ms per item atau saat selesai
                var now = Environment.TickCount64;
                _lastProgressUpdateMs.TryGetValue(item.Id, out var lastMs);
                if (now - lastMs >= 150 || pct >= 100.0)
                {
                    _lastProgressUpdateMs[item.Id] = now;
                    NotifyStateChanged();
                }
            }, ct);

            // Sesuaikan format dan ekstensi item dari berkas aktual hasil unduhan
            var actualExt = Path.GetExtension(filePath)?.TrimStart('.').ToLowerInvariant();
            if (!string.IsNullOrEmpty(actualExt) && !string.Equals(item.Extension, actualExt, StringComparison.OrdinalIgnoreCase))
            {
                item.Extension = actualExt;
            }

            // Verifikasi integritas dan akumulasi ukuran berkas di disk
            FileVerificationResult verifyResult;
            if (item.OutputFilePaths.Count > 1)
            {
                verifyResult = _fileVerifier.VerifyBatch(item.OutputFilePaths, item.Extension);
            }
            else if (item.IsCarousel && !string.IsNullOrEmpty(filePath))
            {
                var siblings = FindCarouselSiblingFiles(filePath);
                if (siblings.Count > 1)
                {
                    item.OutputFilePaths = siblings;
                    verifyResult = _fileVerifier.VerifyBatch(siblings, item.Extension);
                }
                else
                {
                    verifyResult = _fileVerifier.VerifyFile(filePath, item.Extension);
                }
            }
            else
            {
                verifyResult = _fileVerifier.VerifyFile(filePath, item.Extension);
            }

            if (!verifyResult.IsValid)
            {
                throw new InvalidOperationException($"Verifikasi berkas gagal: {verifyResult.ErrorMessage}");
            }

            if (!string.IsNullOrEmpty(verifyResult.ResolvedFilePath) && File.Exists(verifyResult.ResolvedFilePath))
            {
                filePath = verifyResult.ResolvedFilePath;
                item.Extension = Path.GetExtension(filePath).TrimStart('.').ToLowerInvariant();
            }

            lock (_lock)
            {
                item.Status = DownloadStatus.Completed;
                item.ProgressPercentage = 100;
                item.FinishedAt = DateTime.Now;
                item.OutputFilePath = filePath;
                item.IsVerified = true;
                item.VerifiedSizeText = verifyResult.FormattedSize;
                item.TotalSizeText = verifyResult.FormattedSize;
            }

            _lastProgressUpdateMs.TryRemove(item.Id, out _);

            // Simpan ke riwayat unduhan
            _storageService.AddHistory(new HistoryRecord
            {
                Title = item.Title,
                Author = item.Author,
                SubCategory = item.SubCategory,
                Platform = item.Platform,
                Format = item.Extension.ToUpperInvariant(),
                FileSize = verifyResult.FormattedSize,
                IsSuccess = true,
                IsVerified = true,
                FilePath = filePath,
                SourceUrl = item.Url,
                ThumbnailUrl = item.ThumbnailUrl
            });

            try
            {
                OnDownloadCompleted?.Invoke(item);
            }
            catch { }
        }
        catch (OperationCanceledException)
        {
            lock (_lock)
            {
                if (item.Status != DownloadStatus.Paused)
                {
                    item.Status = DownloadStatus.Paused;
                }
            }
        }
        catch (Exception ex)
        {
            lock (_lock)
            {
                item.Status = DownloadStatus.Failed;
                item.ErrorMessage = ex.Message;

                // Proteksi Akun Meta: Deteksi otomatis jika Instagram mengembalikan penalti
                if (item.Platform == PlatformType.Instagram &&
                    (ex.Message.Contains("checkpoint", StringComparison.OrdinalIgnoreCase) ||
                     ex.Message.Contains("429") ||
                     ex.Message.Contains("feedback_required", StringComparison.OrdinalIgnoreCase) ||
                     ex.Message.Contains("rate limit", StringComparison.OrdinalIgnoreCase)))
                {
                    MetaAccountShield.TripCircuitBreaker(ex.Message, hours: 2);

                    // Jeda otomatis semua item antrean Instagram lainnya yang sedang Waiting
                    foreach (var waitingIg in _items.Where(i => i.Platform == PlatformType.Instagram && i.Status == DownloadStatus.Waiting))
                    {
                        waitingIg.Status = DownloadStatus.Paused;
                        waitingIg.ErrorMessage = "[Proteksi Akun Meta] Dijeda otomatis demi keselamatan akun Anda.";
                    }
                }
            }

            _lastProgressUpdateMs.TryRemove(item.Id, out _);

            _storageService.AddHistory(new HistoryRecord
            {
                Title = item.Title,
                Author = item.Author,
                SubCategory = item.SubCategory,
                Platform = item.Platform,
                Format = item.Extension.ToUpperInvariant(),
                FileSize = "--",
                IsSuccess = false,
                ErrorMessage = ex.Message,
                SourceUrl = item.Url,
                ThumbnailUrl = item.ThumbnailUrl
            });
        }
        finally
        {
            NotifyStateChanged();
            DispatchNext();
        }
    }

    private void NotifyStateChanged()
    {
        try
        {
            OnQueueChanged?.Invoke();
        }
        catch { }
    }

    private static List<string> FindCarouselSiblingFiles(string filePath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return [filePath];
            var dir = Path.GetDirectoryName(filePath);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return [filePath];

            var fileName = Path.GetFileName(filePath);
            // Pola nama berkas carousel: "{Title} ({Index} dari {Total}){_collision}.{ext}"
            var match = System.Text.RegularExpressions.Regex.Match(
                fileName, 
                @"^(.*?)\s*\(\d+\s+dari\s+(\d+)\)(?:_(\d+))?\.[a-zA-Z0-9]+$", 
                System.Text.RegularExpressions.RegexOptions.IgnoreCase
            );

            if (!match.Success) return [filePath];

            var basePrefix = match.Groups[1].Value.Trim();
            var totalFilesStr = match.Groups[2].Value;
            var collisionStr = match.Groups[3].Success ? match.Groups[3].Value : null;

            var escapedPrefix = System.Text.RegularExpressions.Regex.Escape(basePrefix);
            var escapedTotal = System.Text.RegularExpressions.Regex.Escape(totalFilesStr);
            var collisionPattern = collisionStr != null ? "_" + System.Text.RegularExpressions.Regex.Escape(collisionStr) : "";
            var fileRegex = new System.Text.RegularExpressions.Regex(
                @"^" + escapedPrefix + @"\s*\(\d+\s+dari\s+" + escapedTotal + @"\)" + collisionPattern + @"\.[a-zA-Z0-9]+$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase
            );

            var matchedFiles = Directory.GetFiles(dir)
                .Where(f => fileRegex.IsMatch(Path.GetFileName(f)))
                .OrderBy(f =>
                {
                    var m = System.Text.RegularExpressions.Regex.Match(Path.GetFileName(f), @"\((\d+)\s+dari\s+\d+\)");
                    return m.Success && int.TryParse(m.Groups[1].Value, out var idx) ? idx : int.MaxValue;
                })
                .ToList();

            return matchedFiles.Count > 0 ? matchedFiles : [filePath];
        }
        catch
        {
            return [filePath];
        }
    }
}
