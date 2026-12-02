using System.IO;
using System.Text.Json;
using FluentAssertions;
using NesiaDownloader.IPC;
using NesiaDownloader.Models;
using NesiaDownloader.Services;
using Xunit;

namespace NesiaDownloader.Tests;

public class IpcSerializationAndSettingsTests
{
    [Fact]
    public void StorageService_ShouldPersistThemeModeAndSidebarCollapsed()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"NesiaTest_{Guid.NewGuid():N}");
        try
        {
            var storage = new StorageService(tempDir);
            var settings = storage.GetSettings();
            settings.ThemeMode.Should().Be("light");
            settings.SidebarCollapsed.Should().BeFalse();

            settings.ThemeMode = "dark";
            settings.SidebarCollapsed = true;
            settings.DefaultQuality = "Best";
            storage.SaveSettings(settings);

            var reloaded = new StorageService(tempDir).GetSettings();
            reloaded.ThemeMode.Should().Be("dark");
            reloaded.SidebarCollapsed.Should().BeTrue();
            reloaded.DefaultQuality.Should().Be("Best");
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void IpcJson_ShouldDeserializeTypeScriptEnqueuePayloadToDownloadItem()
    {
        const string tsPayloadJson = """
        {
          "url": "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
          "platform": "YouTube",
          "title": "Sample Video",
          "author": "TestChannel",
          "thumbnailUrl": "https://i.ytimg.com/vi/dQw4w9WgXcQ/hqdefault.jpg",
          "formatDescription": "YouTube · MP4 · 1080p HD",
          "extension": "mp4",
          "includeSubtitles": true,
          "includeAlbumArt": false,
          "isCarousel": false,
          "directDownloadUrls": ["https://cdn.example.com/media.mp4"]
        }
        """;

        var item = JsonSerializer.Deserialize<DownloadItem>(tsPayloadJson, IpcJson.Options);

        item.Should().NotBeNull();
        item!.Platform.Should().Be(PlatformType.YouTube);
        item.Title.Should().Be("Sample Video");
        item.FormatDescription.Should().Be("YouTube · MP4 · 1080p HD");
        item.Extension.Should().Be("mp4");
        item.IncludeSubtitles.Should().BeTrue();
        item.IncludeAlbumArt.Should().BeFalse();
        item.DirectDownloadUrls.Should().ContainSingle().Which.Should().Be("https://cdn.example.com/media.mp4");
    }

    [Fact]
    public void IpcJson_ShouldSerializeEnumsAsStringsWithCamelCaseKeys()
    {
        var envelope = new IpcResponseEnvelope
        {
            Type = "app:bootstrap",
            RequestId = "req-1",
            Ok = true,
            Payload = new DownloadItemDto
            {
                Id = Guid.NewGuid(),
                Platform = PlatformType.YouTubeMusic,
                Status = DownloadStatus.Downloading,
                Title = "Track 01",
                ProgressPercentage = 42.5
            }
        };

        var json = JsonSerializer.Serialize(envelope, IpcJson.Options);

        json.Should().Contain("\"requestId\":\"req-1\"");
        json.Should().Contain("\"platform\":\"YouTubeMusic\"");
        json.Should().Contain("\"status\":\"Downloading\"");
        json.Should().Contain("\"progressPercentage\":42.5");
    }
}
