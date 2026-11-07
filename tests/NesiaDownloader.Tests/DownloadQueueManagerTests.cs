using System.Collections.Concurrent;
using System.IO;
using NesiaDownloader.Models;
using NesiaDownloader.Services;
using Xunit;

namespace NesiaDownloader.Tests;

public class DownloadQueueManagerTests
{
    public DownloadQueueManagerTests()
    {
        MetaAccountShield.BypassDelayForTesting = true;
        MetaAccountShield.ResetCoolDown();
    }

    private class FakeStorageService : IStorageService
    {
        public event Action? OnHistoryChanged;
        public AppSettings Settings { get; set; } = new() { MaxConcurrentDownloads = 2 };
        public List<HistoryRecord> History { get; } = [];

        public AppSettings GetSettings() => Settings;
        public void SaveSettings(AppSettings settings) => Settings = settings;
        public List<HistoryRecord> GetHistory() => [.. History];
        public void AddHistory(HistoryRecord record)
        {
            History.Add(record);
            OnHistoryChanged?.Invoke();
        }
        public void DeleteHistory(Guid id)
        {
            History.RemoveAll(h => h.Id == id);
            OnHistoryChanged?.Invoke();
        }
        public void ClearFailedHistory()
        {
            History.RemoveAll(h => !h.IsSuccess);
            OnHistoryChanged?.Invoke();
        }
        public void ClearHistory()
        {
            History.Clear();
            OnHistoryChanged?.Invoke();
        }
    }

    private class FakeYtDlpEngine : IYtDlpEngine
    {
        public Func<DownloadItem, Action<double, string, string, string>, CancellationToken, Task<string?>>? DownloadHandler { get; set; }

        public Task<string?> DownloadAsync(DownloadItem item, Action<double, string, string, string> onProgress, CancellationToken ct = default)
        {
            if (DownloadHandler != null)
            {
                return DownloadHandler(item, onProgress, ct);
            }
            return Task.FromResult<string?>("C:\\downloads\\test.mp4");
        }

        public Task<MediaMetadata> GetMetadataAsync(string url, PlatformType platform, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<InstagramProfileMetadata> GetInstagramProfileMetadataAsync(string urlOrUsername, string? sessionId = null, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<TikTokProfileMetadata> GetTikTokProfileMetadataAsync(string urlOrUsername, string? sessionId = null, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<List<ProfileMediaItem>> GetMoreTikTokProfileItemsAsync(string urlOrUsername, int startIndex, int count, string? secUid = null, string? sessionId = null, CancellationToken ct = default) => throw new NotImplementedException();
        public IAsyncEnumerable<ProfileMediaItem> StreamTikTokProfileItemsAsync(string urlOrUsername, int startIndex, string? secUid = null, string? sessionId = null, int? maxCount = null, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<YouTubePlaylistMetadata> GetPlaylistMetadataAsync(string url, PlatformType platform, CancellationToken ct = default) => throw new NotImplementedException();
    }

    private class FakeFileVerifierService : IFileVerifierService
    {
        public bool ShouldPass { get; set; } = true;
        public string? ErrorMessage { get; set; } = null;
        public long FileSize { get; set; } = 1048576; // 1 MB
        public string FormattedSize { get; set; } = "1.0 MB";

        public FileVerificationResult VerifyFile(string? filePath, string? expectedExtension = null)
        {
            if (ShouldPass)
            {
                return new FileVerificationResult(true, null, FileSize, FormattedSize);
            }
            return new FileVerificationResult(false, ErrorMessage ?? "Verifikasi berkas gagal.", 0, "0 B");
        }

        public FileVerificationResult VerifyBatch(IReadOnlyList<string> filePaths, string? expectedExtension = null)
        {
            if (ShouldPass)
            {
                var count = Math.Max(1, filePaths?.Count ?? 1);
                var totalBytes = FileSize * count;
                return new FileVerificationResult(true, null, totalBytes, FileVerifierService.FormatBytes(totalBytes), filePaths?.FirstOrDefault(), count);
            }
            return new FileVerificationResult(false, ErrorMessage ?? "Verifikasi berkas gagal.", 0, "0 B");
        }
    }

    private static DownloadQueueManager CreateManager(
        IYtDlpEngine engine,
        IStorageService storage,
        IFileVerifierService? verifier = null)
    {
        return new DownloadQueueManager(engine, storage, verifier ?? new FakeFileVerifierService());
    }

    [Fact]
    public void Enqueue_AddsItem_AndDispatches()
    {
        var storage = new FakeStorageService();
        var engine = new FakeYtDlpEngine();
        var manager = CreateManager(engine, storage);

        var item = new DownloadItem
        {
            Url = "https://instagram.com/reel/123",
            Title = "Test Reel",
            Platform = PlatformType.Instagram
        };

        manager.Enqueue(item);

        var items = manager.GetItems();
        Assert.Single(items);
        Assert.Equal(item.Id, items[0].Id);
    }

    [Fact]
    public void EnqueueRange_AddsAllItems_Atomically()
    {
        var storage = new FakeStorageService { Settings = new AppSettings { MaxConcurrentDownloads = 1 } };
        // Use a TCS so the first item stays in Downloading and remaining items wait
        var tcs = new TaskCompletionSource<string?>();
        var engine = new FakeYtDlpEngine
        {
            DownloadHandler = async (item, progress, ct) => await tcs.Task
        };
        var manager = CreateManager(engine, storage);

        var batch = new List<DownloadItem>
        {
            new() { Title = "Item 1", Url = "https://test.com/1" },
            new() { Title = "Item 2", Url = "https://test.com/2" },
            new() { Title = "Item 3", Url = "https://test.com/3" }
        };

        manager.EnqueueRange(batch);

        var items = manager.GetItems();
        Assert.Equal(3, items.Count);
        Assert.Equal(3, manager.GetActiveCount());

        tcs.SetResult("done");
    }

    [Fact]
    public async Task DispatchNext_RespectsMaxConcurrentDownloads()
    {
        var storage = new FakeStorageService { Settings = new AppSettings { MaxConcurrentDownloads = 2 } };
        var tcs = new TaskCompletionSource<string?>();
        var engine = new FakeYtDlpEngine
        {
            DownloadHandler = async (item, progress, ct) => await tcs.Task
        };
        var manager = CreateManager(engine, storage);

        var items = Enumerable.Range(1, 5).Select(i => new DownloadItem
        {
            Title = $"Item {i}",
            Url = $"https://test.com/{i}"
        }).ToList();

        manager.EnqueueRange(items);
        await Task.Delay(50); // Give background task time to dispatch

        var currentItems = manager.GetItems();
        var downloadingCount = currentItems.Count(i => i.Status == DownloadStatus.Downloading);
        var waitingCount = currentItems.Count(i => i.Status == DownloadStatus.Waiting);

        Assert.Equal(2, downloadingCount);
        Assert.Equal(3, waitingCount);

        tcs.SetResult("done");
    }

    [Fact]
    public async Task DispatchNext_ExecutesFIFO_OldestFirst()
    {
        var storage = new FakeStorageService { Settings = new AppSettings { MaxConcurrentDownloads = 1 } };
        var startedItems = new List<string>();
        var tcs = new TaskCompletionSource<string?>();

        var engine = new FakeYtDlpEngine
        {
            DownloadHandler = async (item, progress, ct) =>
            {
                lock (startedItems) { startedItems.Add(item.Title); }
                return await tcs.Task;
            }
        };
        var manager = CreateManager(engine, storage);

        var item1 = new DownloadItem { Title = "First", Url = "https://test.com/1" };
        var item2 = new DownloadItem { Title = "Second", Url = "https://test.com/2" };

        manager.Enqueue(item1);
        manager.Enqueue(item2);

        await Task.Delay(50);

        lock (startedItems)
        {
            Assert.Single(startedItems);
            Assert.Equal("First", startedItems[0]);
        }

        tcs.SetResult("done");
    }

    [Fact]
    public async Task Pause_And_Resume_Item_OperatesCorrectly()
    {
        var storage = new FakeStorageService { Settings = new AppSettings { MaxConcurrentDownloads = 1 } };
        var tcs = new TaskCompletionSource<string?>();
        var engine = new FakeYtDlpEngine
        {
            DownloadHandler = async (item, progress, ct) =>
            {
                using (ct.Register(() => tcs.TrySetCanceled()))
                {
                    return await tcs.Task;
                }
            }
        };
        var manager = CreateManager(engine, storage);

        var item = new DownloadItem { Title = "Pausable", Url = "https://test.com/p" };
        manager.Enqueue(item);
        await Task.Delay(50);

        Assert.Equal(DownloadStatus.Downloading, item.Status);

        manager.Pause(item.Id);
        await Task.Delay(50);

        Assert.Equal(DownloadStatus.Paused, item.Status);

        // Reset engine with immediate completion
        engine.DownloadHandler = (i, p, c) => Task.FromResult<string?>("C:\\path.mp4");
        manager.Resume(item.Id);
        await Task.Delay(100);

        Assert.Equal(DownloadStatus.Completed, item.Status);
    }

    [Fact]
    public void Cancel_RemovesItemFromQueue()
    {
        var storage = new FakeStorageService { Settings = new AppSettings { MaxConcurrentDownloads = 1 } };
        var tcs = new TaskCompletionSource<string?>();
        var engine = new FakeYtDlpEngine
        {
            DownloadHandler = async (item, progress, ct) => await tcs.Task
        };
        var manager = CreateManager(engine, storage);

        var item = new DownloadItem { Title = "Cancellable", Url = "https://test.com/c" };
        manager.Enqueue(item);

        manager.Cancel(item.Id);

        Assert.Empty(manager.GetItems());
        tcs.TrySetCanceled();
    }

    [Fact]
    public async Task PauseAll_And_ResumeAll_OperatesCorrectly()
    {
        var storage = new FakeStorageService { Settings = new AppSettings { MaxConcurrentDownloads = 2 } };
        var tcs = new TaskCompletionSource<string?>();
        var engine = new FakeYtDlpEngine
        {
            DownloadHandler = async (item, progress, ct) =>
            {
                using (ct.Register(() => tcs.TrySetCanceled()))
                {
                    return await tcs.Task;
                }
            }
        };
        var manager = CreateManager(engine, storage);

        var items = Enumerable.Range(1, 3).Select(i => new DownloadItem
        {
            Title = $"Item {i}",
            Url = $"https://test.com/{i}"
        }).ToList();

        manager.EnqueueRange(items);
        await Task.Delay(50);

        manager.PauseAll();
        await Task.Delay(50);

        var pausedList = manager.GetItems();
        Assert.All(pausedList, i => Assert.Equal(DownloadStatus.Paused, i.Status));

        // Resume all
        engine.DownloadHandler = (i, p, c) => Task.FromResult<string?>("C:\\done.mp4");
        manager.ResumeAll();
        await Task.Delay(100);

        var completedList = manager.GetItems();
        Assert.All(completedList, i => Assert.Equal(DownloadStatus.Completed, i.Status));
    }

    [Fact]
    public void CancelAll_EmptiesQueue()
    {
        var storage = new FakeStorageService();
        var tcs = new TaskCompletionSource<string?>();
        var engine = new FakeYtDlpEngine
        {
            DownloadHandler = async (item, progress, ct) => await tcs.Task
        };
        var manager = CreateManager(engine, storage);

        var items = Enumerable.Range(1, 4).Select(i => new DownloadItem
        {
            Title = $"Item {i}",
            Url = $"https://test.com/{i}"
        }).ToList();

        manager.EnqueueRange(items);
        Assert.Equal(4, manager.GetItems().Count);

        manager.CancelAll();

        Assert.Empty(manager.GetItems());
        tcs.TrySetCanceled();
    }

    [Fact]
    public async Task ClearCompleted_RemovesOnlyCompletedItems()
    {
        var storage = new FakeStorageService { Settings = new AppSettings { MaxConcurrentDownloads = 1 } };
        var tcs = new TaskCompletionSource<string?>();
        var engine = new FakeYtDlpEngine
        {
            DownloadHandler = (item, progress, ct) =>
            {
                if (item.Title == "Completed Item")
                    return Task.FromResult<string?>("C:\\ok.mp4");
                return tcs.Task;
            }
        };
        var manager = CreateManager(engine, storage);

        var completedItem = new DownloadItem { Title = "Completed Item", Url = "https://test.com/ok" };
        var waitingItem = new DownloadItem { Title = "Waiting Item", Url = "https://test.com/wait" };

        manager.Enqueue(completedItem);
        await Task.Delay(100);

        Assert.Equal(DownloadStatus.Completed, completedItem.Status);

        manager.Enqueue(waitingItem);
        await Task.Delay(50);

        Assert.Equal(2, manager.GetItems().Count);

        manager.ClearCompleted();

        var remaining = manager.GetItems();
        Assert.Single(remaining);
        Assert.Equal("Waiting Item", remaining[0].Title);

        tcs.SetResult("done");
    }

    [Fact]
    public async Task RetryFailed_ResumesOnlyFailedItems()
    {
        var storage = new FakeStorageService { Settings = new AppSettings { MaxConcurrentDownloads = 1 } };
        var shouldFail = true;
        var engine = new FakeYtDlpEngine
        {
            DownloadHandler = (item, progress, ct) =>
            {
                if (shouldFail)
                    throw new InvalidOperationException("Network glitch");
                return Task.FromResult<string?>("C:\\success.mp4");
            }
        };
        var manager = CreateManager(engine, storage);

        var item = new DownloadItem { Title = "Retry Item", Url = "https://test.com/fail" };
        manager.Enqueue(item);
        await Task.Delay(100);

        Assert.Equal(DownloadStatus.Failed, item.Status);
        Assert.Equal("Network glitch", item.ErrorMessage);

        shouldFail = false;
        manager.RetryFailed();
        await Task.Delay(100);

        Assert.Equal(DownloadStatus.Completed, item.Status);
        Assert.Null(item.ErrorMessage);
    }

    [Fact]
    public async Task DownloadAsync_Success_InvokesEvent_And_AddsHistory()
    {
        var storage = new FakeStorageService { Settings = new AppSettings { MaxConcurrentDownloads = 1 } };
        var engine = new FakeYtDlpEngine
        {
            DownloadHandler = (item, progress, ct) =>
            {
                progress(100, "15 MB/s", "00:00", "50 MB");
                return Task.FromResult<string?>("C:\\downloads\\video.mp4");
            }
        };
        var manager = CreateManager(engine, storage);

        DownloadItem? completedItem = null;
        manager.OnDownloadCompleted += item => completedItem = item;

        var downloadItem = new DownloadItem
        {
            Title = "Viral Video",
            Url = "https://instagram.com/reel/xyz",
            Platform = PlatformType.Instagram,
            Extension = "mp4"
        };

        manager.Enqueue(downloadItem);
        await Task.Delay(100);

        Assert.NotNull(completedItem);
        Assert.Equal("Viral Video", completedItem.Title);
        Assert.Equal(DownloadStatus.Completed, completedItem.Status);
        Assert.Equal(100, completedItem.ProgressPercentage);
        Assert.Equal("C:\\downloads\\video.mp4", completedItem.OutputFilePath);

        var history = storage.GetHistory();
        Assert.Single(history);
        Assert.True(history[0].IsSuccess);
        Assert.Equal("Viral Video", history[0].Title);
        Assert.Equal("MP4", history[0].Format);
    }

    [Fact]
    public async Task DownloadAsync_ProgressThrottling_SuppressesIntermediateUpdates()
    {
        var storage = new FakeStorageService { Settings = new AppSettings { MaxConcurrentDownloads = 1 } };
        var queueChangedEvents = 0;
        var engine = new FakeYtDlpEngine
        {
            DownloadHandler = (item, progress, ct) =>
            {
                // Fire rapid callbacks in tight loop (under 150ms)
                for (int i = 1; i <= 10; i++)
                {
                    progress(i * 5, "5 MB/s", "00:05", "10 MB");
                }
                // Final 100% callback
                progress(100, "5 MB/s", "00:00", "10 MB");
                return Task.FromResult<string?>("C:\\done.mp4");
            }
        };
        var manager = CreateManager(engine, storage);
        manager.OnQueueChanged += () => Interlocked.Increment(ref queueChangedEvents);

        var item = new DownloadItem { Title = "Throttled Item", Url = "https://test.com/t" };
        manager.Enqueue(item);
        await Task.Delay(100);

        // Without throttling, 10 intermediate + 1 final + enqueue/start/complete events would produce ~15+ events.
        // With throttling, all rapid intermediate events within milliseconds are coalesced into at most 1!
        Assert.True(queueChangedEvents < 8, $"Expected throttled events < 8, got {queueChangedEvents}");
    }

    [Theory]
    [InlineData(0, "0%")]
    [InlineData(50, "50%")]
    [InlineData(51, "51%")]
    [InlineData(51.25, "51.25%")]
    [InlineData(100, "100%")]
    [InlineData(-10, "0%")]
    [InlineData(150, "100%")]
    public void DownloadItem_ProgressWidthCss_FormatsCorrectly(double percentage, string expected)
    {
        var item = new DownloadItem { ProgressPercentage = percentage };
        Assert.Equal(expected, item.ProgressWidthCss);
    }

    [Fact]
    public void DownloadItem_ProgressWidthCss_RespectsInvariantCulture_EvenUnderIndonesianCulture()
    {
        var previousCulture = System.Threading.Thread.CurrentThread.CurrentCulture;
        try
        {
            System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("id-ID");
            var item = new DownloadItem { ProgressPercentage = 51.5 };
            // In id-ID culture, standard double.ToString() uses comma (51,5)
            // ProgressWidthCss MUST use dot (51.5%) for valid CSS
            Assert.Equal("51.5%", item.ProgressWidthCss);
            Assert.DoesNotContain(",", item.ProgressWidthCss);
        }
        finally
        {
            System.Threading.Thread.CurrentThread.CurrentCulture = previousCulture;
        }
    }

    [Fact]
    public async Task ProcessDownloadItem_WhenVerificationFails_MarksItemAsFailed()
    {
        var storage = new FakeStorageService { Settings = new AppSettings { MaxConcurrentDownloads = 1 } };
        var engine = new FakeYtDlpEngine
        {
            DownloadHandler = (item, progress, ct) => Task.FromResult<string?>("C:\\corrupted.mp4")
        };
        var verifier = new FakeFileVerifierService
        {
            ShouldPass = false,
            ErrorMessage = "Magic bytes tidak valid untuk ekstensi .mp4"
        };
        var manager = CreateManager(engine, storage, verifier);

        var item = new DownloadItem
        {
            Title = "Corrupted Media",
            Url = "https://instagram.com/reel/bad",
            Extension = "mp4"
        };

        manager.Enqueue(item);
        await Task.Delay(100);

        Assert.Equal(DownloadStatus.Failed, item.Status);
        Assert.False(item.IsVerified);
        Assert.Contains("Verifikasi berkas gagal", item.ErrorMessage);
        Assert.Contains("Magic bytes tidak valid", item.ErrorMessage);
    }

    [Fact]
    public async Task ProcessDownloadItem_WhenVerificationSucceeds_MarksItemAsVerifiedAndCompleted()
    {
        var storage = new FakeStorageService { Settings = new AppSettings { MaxConcurrentDownloads = 1 } };
        var engine = new FakeYtDlpEngine
        {
            DownloadHandler = (item, progress, ct) => Task.FromResult<string?>("C:\\valid.mp4")
        };
        var verifier = new FakeFileVerifierService
        {
            ShouldPass = true,
            FileSize = 5242880,
            FormattedSize = "5.0 MB"
        };
        var manager = CreateManager(engine, storage, verifier);

        var item = new DownloadItem
        {
            Title = "Good Media",
            Url = "https://instagram.com/reel/good",
            Extension = "mp4"
        };

        manager.Enqueue(item);
        await Task.Delay(100);

        Assert.Equal(DownloadStatus.Completed, item.Status);
        Assert.True(item.IsVerified);
        Assert.Equal("5.0 MB", item.VerifiedSizeText);

        var history = storage.GetHistory();
        Assert.Single(history);
        Assert.True(history[0].IsVerified);
    }

    [Fact]
    public async Task ProcessDownloadItem_ProgressNeverRegresses_WhenEngineReportsZeroMidDownload()
    {
        var storage = new FakeStorageService { Settings = new AppSettings { MaxConcurrentDownloads = 1 } };
        var engine = new FakeYtDlpEngine
        {
            DownloadHandler = (item, progress, ct) =>
            {
                // Simulasi: progres mencapai 73%
                progress(73.0, "186,8 KB/dtk", "3 dtk lagi", "790,6 KB");
                Assert.Equal(73.0, item.ProgressPercentage);

                // Simulasi bug lama: berganti berkas carousel mengirim 0.0%
                progress(0.0, "Menghubungkan...", "--", "--");
                // Harus tetap 73.0%, tidak boleh anjlok ke 0%
                Assert.Equal(73.0, item.ProgressPercentage);

                // Simulasi: berkas berikutnya mencapai 75%
                progress(75.0, "200,0 KB/dtk", "2 dtk lagi", "850,0 KB");
                Assert.Equal(75.0, item.ProgressPercentage);

                return Task.FromResult<string?>("C:\\carousel.mp4");
            }
        };
        var verifier = new FakeFileVerifierService { ShouldPass = true };
        var manager = CreateManager(engine, storage, verifier);

        var item = new DownloadItem
        {
            Title = "Carousel Item",
            Url = "https://www.tiktok.com/@user/video/123",
            IsCarousel = true
        };

        manager.Enqueue(item);
        await Task.Delay(100);

        Assert.Equal(DownloadStatus.Completed, item.Status);
        Assert.Equal(100.0, item.ProgressPercentage);
    }

    [Fact]
    public async Task ProcessDownloadItem_SanitizesSpeedText_DoesNotAcceptConnectionOrRetryStatus()
    {
        var storage = new FakeStorageService { Settings = new AppSettings { MaxConcurrentDownloads = 1 } };
        var engine = new FakeYtDlpEngine
        {
            DownloadHandler = (item, progress, ct) =>
            {
                progress(20.0, "150,0 KB/dtk", "5 dtk lagi", "1.0 MB");
                Assert.Equal("150,0 KB/dtk", item.SpeedText);

                // Kirim status teks koneksi
                progress(20.0, "Menghubungkan...", "--", "--");
                // SpeedText tidak boleh tertimpa status Menghubungkan
                Assert.Equal("150,0 KB/dtk", item.SpeedText);

                // Kirim status Mencoba ulang
                progress(20.0, "Mencoba ulang...", "--", "--");
                Assert.Equal("150,0 KB/dtk", item.SpeedText);

                return Task.FromResult<string?>("C:\\test.mp4");
            }
        };
        var verifier = new FakeFileVerifierService { ShouldPass = true };
        var manager = CreateManager(engine, storage, verifier);

        var item = new DownloadItem
        {
            Title = "Test Item",
            Url = "https://instagram.com/reel/123"
        };

        manager.Enqueue(item);
        await Task.Delay(100);

        Assert.Equal(DownloadStatus.Completed, item.Status);
    }

    [Fact]
    public async Task DispatchNext_SupportsUpTo8ConcurrentDownloads()
    {
        var storage = new FakeStorageService { Settings = new AppSettings { MaxConcurrentDownloads = 8 } };
        var activeDownloadTcs = new TaskCompletionSource<bool>();
        var startedCount = 0;

        var engine = new FakeYtDlpEngine
        {
            DownloadHandler = async (item, progress, ct) =>
            {
                Interlocked.Increment(ref startedCount);
                await activeDownloadTcs.Task;
                return "C:\\test.mp4";
            }
        };

        var verifier = new FakeFileVerifierService { ShouldPass = true };
        var manager = CreateManager(engine, storage, verifier);

        var items = Enumerable.Range(1, 10).Select(i => new DownloadItem
        {
            Title = $"Item {i}",
            Url = $"https://tiktok.com/@user/video/{i}"
        }).ToList();

        manager.EnqueueRange(items);
        await Task.Delay(150);

        // Harus menjalankan tepat 8 item secara bersamaan (karena batas maksimal 8)
        Assert.Equal(8, startedCount);
        Assert.Equal(8, manager.GetItems().Count(i => i.Status == DownloadStatus.Downloading));
        Assert.Equal(2, manager.GetItems().Count(i => i.Status == DownloadStatus.Waiting));

        activeDownloadTcs.SetResult(true);
        await Task.Delay(150);
    }

    [Fact]
    public async Task ProcessDownloadItem_HighSpeedReporting_HandlesMegaBytesPerSecond()
    {
        var storage = new FakeStorageService { Settings = new AppSettings { MaxConcurrentDownloads = 1 } };
        var engine = new FakeYtDlpEngine
        {
            DownloadHandler = (item, progress, ct) =>
            {
                progress(45.0, "15,80 MB/dtk", "2 dtk lagi", "35.5 MB");
                Assert.Equal("15,80 MB/dtk", item.SpeedText);
                Assert.Equal("2 dtk lagi", item.EtaText);
                Assert.Equal("35.5 MB", item.TotalSizeText);

                progress(85.0, "24,20 MB/dtk", "1 dtk lagi", "35.5 MB");
                Assert.Equal("24,20 MB/dtk", item.SpeedText);

                return Task.FromResult<string?>("C:\\test.mp4");
            }
        };
        var verifier = new FakeFileVerifierService { ShouldPass = true };
        var manager = CreateManager(engine, storage, verifier);

        var item = new DownloadItem
        {
            Title = "Turbo Item",
            Url = "https://tiktok.com/@user/video/turbo"
        };

        manager.Enqueue(item);
        await Task.Delay(100);

        Assert.Equal(DownloadStatus.Completed, item.Status);
    }

    [Fact]
    public async Task ProcessDownloadItem_WithRealFileVerifier_AutoAdjustsWebpWhenJpgExpected()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "DQM_FormatTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var fakeJpgPath = Path.Combine(tempDir, "instagram_carousel_photo.jpg");
            // RIFF .... WEBP
            var webpBytes = new byte[]
            {
                0x52, 0x49, 0x46, 0x46, 0x20, 0x00, 0x00, 0x00, 0x57, 0x45, 0x42, 0x50, 0x56, 0x50, 0x38, 0x20,
                0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00
            };
            File.WriteAllBytes(fakeJpgPath, webpBytes);

            var storage = new FakeStorageService();
            var engine = new FakeYtDlpEngine
            {
                DownloadHandler = (item, progress, ct) =>
                {
                    progress(100.0, "1 MB/dtk", "Selesai", "24 B");
                    return Task.FromResult<string?>(fakeJpgPath);
                }
            };
            var realVerifier = new FileVerifierService();
            var manager = new DownloadQueueManager(engine, storage, realVerifier);

            var item = new DownloadItem
            {
                Title = "Instagram Photo Item",
                Url = "https://instagram.com/p/test12345",
                Platform = PlatformType.Instagram,
                Extension = "jpg",
                FormatDescription = "Instagram · Carousel (3 Berkas) · 1080p @dosyfitriyanii"
            };

            manager.Enqueue(item);
            await Task.Delay(200);

            Assert.Equal(DownloadStatus.Completed, item.Status);
            Assert.True(item.IsVerified);
            Assert.Equal("webp", item.Extension);
            Assert.EndsWith(".webp", item.OutputFilePath);
            Assert.True(File.Exists(item.OutputFilePath));
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public async Task ProcessDownloadItem_CarouselWithMultipleFiles_VerifiesAllAndReportsAccumulatedSize()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "NesiaCarouselTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            // Buat 10 file JPEG valid (masing-masing 775.577 byte = 757.4 KB)
            const int singleFileSize = 775577; // 757.4 KB
            var singleFileBytes = new byte[singleFileSize];
            singleFileBytes[0] = 0xFF;
            singleFileBytes[1] = 0xD8;
            singleFileBytes[2] = 0xFF;
            singleFileBytes[3] = 0xE0;

            var filePaths = new List<string>();
            for (int i = 1; i <= 10; i++)
            {
                var filePath = Path.Combine(tempDir, $"TikTok_Carousel ({i} dari 10).jpg");
                File.WriteAllBytes(filePath, singleFileBytes);
                filePaths.Add(filePath);
            }

            var storage = new FakeStorageService();
            var engine = new FakeYtDlpEngine
            {
                DownloadHandler = (item, progress, ct) =>
                {
                    item.OutputFilePaths = filePaths;
                    progress(100.0, "0 B/dtk", "Selesai", "7.40 MB");
                    return Task.FromResult<string?>(filePaths[0]);
                }
            };
            var realVerifier = new FileVerifierService();
            var manager = new DownloadQueueManager(engine, storage, realVerifier);

            var item = new DownloadItem
            {
                Title = "TikTok Carousel Post",
                Url = "https://www.tiktok.com/@user/video/123456789",
                Platform = PlatformType.TikTok,
                Extension = "jpg",
                IsCarousel = true,
                FormatDescription = "TikTok · Carousel · 10 Item"
            };

            manager.Enqueue(item);
            await Task.Delay(200);

            Assert.Equal(DownloadStatus.Completed, item.Status);
            Assert.True(item.IsVerified);
            // Akumulasi 10 file: 7.755.770 bytes = 7.40 MB, BUKAN 757.4 KB!
            Assert.Equal("7.40 MB", item.VerifiedSizeText);
            Assert.Equal("7.40 MB", item.TotalSizeText);

            var history = storage.GetHistory();
            Assert.Single(history);
            Assert.Equal("7.40 MB", history[0].FileSize);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public async Task ProcessDownloadItem_CarouselWithSiblingFilesFallback_VerifiesAllAndReportsAccumulatedSize()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "NesiaCarouselFallbackTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            // Buat 5 file JPEG valid (masing-masing 100 KB)
            const int singleFileSize = 100 * 1024;
            var singleFileBytes = new byte[singleFileSize];
            singleFileBytes[0] = 0xFF;
            singleFileBytes[1] = 0xD8;
            singleFileBytes[2] = 0xFF;
            singleFileBytes[3] = 0xE0;

            var filePaths = new List<string>();
            for (int i = 1; i <= 5; i++)
            {
                var filePath = Path.Combine(tempDir, $"Album Liburan ({i} dari 5).jpg");
                File.WriteAllBytes(filePath, singleFileBytes);
                filePaths.Add(filePath);
            }

            var storage = new FakeStorageService();
            var engine = new FakeYtDlpEngine
            {
                DownloadHandler = (item, progress, ct) =>
                {
                    // Simulasi OutputFilePaths BELUM diisi, hanya return path file 1
                    progress(100.0, "0 B/dtk", "Selesai", "500.0 KB");
                    return Task.FromResult<string?>(filePaths[0]);
                }
            };
            var realVerifier = new FileVerifierService();
            var manager = new DownloadQueueManager(engine, storage, realVerifier);

            var item = new DownloadItem
            {
                Title = "Album Liburan",
                Url = "https://www.tiktok.com/@user/photo/987654321",
                Platform = PlatformType.TikTok,
                Extension = "jpg",
                IsCarousel = true,
                FormatDescription = "TikTok · Carousel · 5 Item"
            };

            manager.Enqueue(item);
            await Task.Delay(200);

            Assert.Equal(DownloadStatus.Completed, item.Status);
            Assert.True(item.IsVerified);
            // Harus berhasil mendeteksi ke-5 file via fallback saudara carousel: 5 * 100 KB = 500.0 KB
            Assert.Equal("500.0 KB", item.VerifiedSizeText);
            Assert.Equal("500.0 KB", item.TotalSizeText);
            Assert.Equal(5, item.OutputFilePaths.Count);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }
}
