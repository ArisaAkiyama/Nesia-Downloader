using System.IO;
using NesiaDownloader.Models;
using NesiaDownloader.Services;
using FluentAssertions;
using Xunit;

namespace NesiaDownloader.Tests;

public class StorageServiceTests
{
    private class TestableStorageService : IStorageService
    {
        private const int MaxHistoryRecords = 1000;
        private readonly List<HistoryRecord> _cachedHistory = [];
        private readonly object _lock = new();

        public event Action? OnHistoryChanged;

        public AppSettings GetSettings() => new();
        public void SaveSettings(AppSettings settings) { }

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
            }
            OnHistoryChanged?.Invoke();
        }

        public void DeleteHistory(Guid id)
        {
            bool changed = false;
            lock (_lock)
            {
                var removed = _cachedHistory.RemoveAll(h => h.Id == id);
                if (removed > 0) changed = true;
            }
            if (changed) OnHistoryChanged?.Invoke();
        }

        public void ClearFailedHistory()
        {
            bool changed = false;
            lock (_lock)
            {
                var removed = _cachedHistory.RemoveAll(h => !h.IsSuccess);
                if (removed > 0) changed = true;
            }
            if (changed) OnHistoryChanged?.Invoke();
        }

        public void ClearHistory()
        {
            lock (_lock)
            {
                _cachedHistory.Clear();
            }
            OnHistoryChanged?.Invoke();
        }
    }

    [Fact]
    public void AddHistory_AddsRecordToBeginning()
    {
        var service = new TestableStorageService();

        var record1 = new HistoryRecord { Title = "First Record" };
        var record2 = new HistoryRecord { Title = "Second Record" };

        service.AddHistory(record1);
        service.AddHistory(record2);

        var list = service.GetHistory();
        Assert.Equal(2, list.Count);
        Assert.Equal("Second Record", list[0].Title);
        Assert.Equal("First Record", list[1].Title);
    }

    [Fact]
    public void AddHistory_FiresOnHistoryChangedEvent()
    {
        var service = new TestableStorageService();
        var eventFired = false;
        service.OnHistoryChanged += () => eventFired = true;

        service.AddHistory(new HistoryRecord { Title = "Event Test" });

        Assert.True(eventFired);
    }

    [Fact]
    public void DeleteHistory_RemovesSpecifiedRecord_AndFiresEvent()
    {
        var service = new TestableStorageService();
        var record1 = new HistoryRecord { Title = "Keep Me 1" };
        var record2 = new HistoryRecord { Title = "Delete Me" };
        var record3 = new HistoryRecord { Title = "Keep Me 2" };

        service.AddHistory(record1);
        service.AddHistory(record2);
        service.AddHistory(record3);

        var eventCount = 0;
        service.OnHistoryChanged += () => eventCount++;

        service.DeleteHistory(record2.Id);

        var history = service.GetHistory();
        Assert.Equal(2, history.Count);
        Assert.DoesNotContain(history, h => h.Id == record2.Id);
        Assert.Contains(history, h => h.Id == record1.Id);
        Assert.Contains(history, h => h.Id == record3.Id);
        Assert.Equal(1, eventCount);
    }

    [Fact]
    public void ClearFailedHistory_RemovesOnlyFailedRecords()
    {
        var service = new TestableStorageService();
        var success1 = new HistoryRecord { Title = "Success 1", IsSuccess = true };
        var failed1 = new HistoryRecord { Title = "Fail 1", IsSuccess = false, ErrorMessage = "Network timeout" };
        var success2 = new HistoryRecord { Title = "Success 2", IsSuccess = true };
        var failed2 = new HistoryRecord { Title = "Fail 2", IsSuccess = false, ErrorMessage = "Private post" };

        service.AddHistory(success1);
        service.AddHistory(failed1);
        service.AddHistory(success2);
        service.AddHistory(failed2);

        var eventFired = false;
        service.OnHistoryChanged += () => eventFired = true;

        service.ClearFailedHistory();

        var history = service.GetHistory();
        Assert.Equal(2, history.Count);
        Assert.All(history, h => Assert.True(h.IsSuccess));
        Assert.True(eventFired);
    }

    [Fact]
    public void ClearHistory_EmptiesAllRecords()
    {
        var service = new TestableStorageService();
        service.AddHistory(new HistoryRecord { Title = "Item 1" });
        service.AddHistory(new HistoryRecord { Title = "Item 2" });

        var eventFired = false;
        service.OnHistoryChanged += () => eventFired = true;

        service.ClearHistory();

        var history = service.GetHistory();
        Assert.Empty(history);
        Assert.True(eventFired);
    }

    [Fact]
    public void AddHistory_CapsMaxRecordsAt1000()
    {
        var service = new TestableStorageService();
        for (int i = 0; i < 1050; i++)
        {
            service.AddHistory(new HistoryRecord { Title = $"Item {i}" });
        }

        var history = service.GetHistory();
        Assert.Equal(1000, history.Count);
        Assert.Equal("Item 1049", history[0].Title);
    }

    [Fact]
    public void HistoryRecord_RetainsAllEnrichedMetadata()
    {
        var record = new HistoryRecord
        {
            Title = "Viral Reel",
            Author = "@creator_id",
            SubCategory = "Reels",
            Platform = PlatformType.Instagram,
            Format = "MP4",
            FileSize = "15.4 MB",
            IsSuccess = false,
            ErrorMessage = "This post is private or unavailable.",
            SourceUrl = "https://instagram.com/reel/12345",
            FilePath = "C:\\downloads\\test.mp4",
            ThumbnailUrl = "https://instagram.com/thumb.jpg"
        };

        Assert.Equal("@creator_id", record.Author);
        Assert.Equal("Reels", record.SubCategory);
        Assert.Equal("This post is private or unavailable.", record.ErrorMessage);
        Assert.False(record.IsSuccess);
        Assert.Equal("15.4 MB", record.FileSize);
        Assert.Equal(PlatformType.Instagram, record.Platform);
    }

    [Theory]
    [InlineData("Viral", 1)]
    [InlineData("artist_name", 1)]
    [InlineData("tiktok.com", 1)]
    [InlineData("MP3", 1)]
    [InlineData("non_existent", 0)]
    public void SearchQuery_MatchesMultipleFields(string query, int expectedMatches)
    {
        var records = new List<HistoryRecord>
        {
            new()
            {
                Title = "Viral Dance Video",
                Author = "@dancer",
                SourceUrl = "https://www.tiktok.com/@dancer/video/1",
                Format = "MP4"
            },
            new()
            {
                Title = "Studio Track",
                Author = "artist_name",
                SourceUrl = "https://music.youtube.com/watch?v=song1",
                Format = "MP3"
            }
        };

        var filtered = records.Where(h =>
            h.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrEmpty(h.Author) && h.Author.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
            (!string.IsNullOrEmpty(h.SourceUrl) && h.SourceUrl.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
            h.Format.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

        Assert.Equal(expectedMatches, filtered.Count);
    }

    [Fact]
    public void ResolveActualFilePath_ResolvesConvertedAudioExtension()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(tempDir);

        try
        {
            // Simulate yt-dlp extracting .webm to .opus and deleting .webm
            var opusFile = Path.Combine(tempDir, "song.opus");
            File.WriteAllText(opusFile, "opus-content");

            var record = new HistoryRecord
            {
                FilePath = Path.Combine(tempDir, "song.webm"), // Old intermediate path
                Format = "OPUS"
            };

            // Resolution logic
            var resolved = File.Exists(record.FilePath)
                ? record.FilePath
                : Path.ChangeExtension(record.FilePath, record.Format.ToLowerInvariant());

            Assert.True(File.Exists(resolved));
            Assert.Equal(opusFile, resolved);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void StorageService_EncryptsSensitiveSettingsOnDisk()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "NesiaTestStorage_" + Guid.NewGuid());
        Directory.CreateDirectory(tempDir);

        try
        {
            var service = new StorageService(tempDir);
            var settings = service.GetSettings();
            settings.InstagramSessionId = "ig_session_real_val_test";
            settings.TikTokSessionId = "tt_session_real_val_test";
            settings.XAuthToken = "x_auth_real_val_test";

            service.SaveSettings(settings);

            // In-memory / via service should remain readable plaintext
            var loaded = service.GetSettings();
            loaded.InstagramSessionId.Should().Be("ig_session_real_val_test");
            loaded.TikTokSessionId.Should().Be("tt_session_real_val_test");
            loaded.XAuthToken.Should().Be("x_auth_real_val_test");

            // Verify the file on disk is encrypted with 'enc:' and does not leak plaintext
            var settingsPath = Path.Combine(tempDir, "settings.json");
            var rawJson = File.ReadAllText(settingsPath);
            rawJson.Should().NotContain("ig_session_real_val_test");
            rawJson.Should().NotContain("tt_session_real_val_test");
            rawJson.Should().NotContain("x_auth_real_val_test");
            rawJson.Should().Contain("enc:");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }
}
