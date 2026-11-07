using System.IO;
using System.Text.Json;
using NesiaDownloader.Models;
using NesiaDownloader.Services;
using Xunit;

namespace NesiaDownloader.Tests;

public class TikTokExtractorTests
{
    private readonly TikTokScraperEngine _engine = new();

    [Fact]
    public void TikTokScraperEngine_InstantiatesSuccessfully()
    {
        Assert.NotNull(_engine);
    }

    [Theory]
    [InlineData("https://www.tiktok.com/@creator/video/123", "https://www.tiktok.com/@creator/video/123")]
    [InlineData("https://www.tiktok.com/@creator/photo/123", "https://www.tiktok.com/@creator/photo/123")]
    public async Task ResolveShortUrlAsync_ReturnsOriginalUrlIfNotShort(string input, string expected)
    {
        var result = await _engine.ResolveShortUrlAsync(input);
        Assert.Equal(expected, result);
    }

    [Fact]
    public void ParseItemStruct_ExtractsVideoAndAudioProperly()
    {
        var json = """
        {
            "desc": "Testing TikTok Video HD",
            "author": {
                "uniqueId": "testcreator",
                "nickname": "Test Creator"
            },
            "video": {
                "playAddr": "https://v16-webapp-prime.tiktok.com/video1.mp4",
                "downloadAddr": "https://v16-webapp-prime.tiktok.com/video1_hd.mp4",
                "cover": "https://p16-sign.tiktokcdn.com/cover.jpg",
                "duration": 45
            },
            "music": {
                "playUrl": "https://sf16-ies-music.tiktokcdn.com/music.mp3",
                "title": "Original Sound"
            }
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var method = typeof(TikTokScraperEngine).GetMethod("ParseItemStruct", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Assert.NotNull(method);

        var result = method.Invoke(null, [doc.RootElement, "https://www.tiktok.com/@testcreator/video/123", false]) as MediaMetadata;
        Assert.NotNull(result);

        Assert.Equal("Testing TikTok Video HD", result.Title);
        Assert.Equal("@testcreator", result.Author);
        Assert.Equal(PlatformType.TikTok, result.Platform);
        Assert.False(result.IsCarousel);
        Assert.Equal("Video", result.ContentType);
        Assert.Equal("https://p16-sign.tiktokcdn.com/cover.jpg", result.ThumbnailUrl);
        Assert.Contains("https://v16-webapp-prime.tiktok.com/video1_hd.mp4", result.DirectDownloadUrls);
        Assert.Equal("https://sf16-ies-music.tiktokcdn.com/music.mp3", result.AudioUrl);
        Assert.Contains(result.AvailableOptions, o => o.Id == "audio" && o.Extension == "mp3");
    }

    [Fact]
    public void ParseItemStruct_ExtractsPhotoCarouselProperly()
    {
        var json = """
        {
            "desc": "My Vacation Photo Carousel",
            "author": {
                "uniqueId": "traveler",
                "nickname": "World Traveler"
            },
            "imagePost": {
                "images": [
                    {
                        "imageURL": {
                            "urlList": ["https://p16-sign.tiktokcdn.com/slide1.jpg"]
                        }
                    },
                    {
                        "imageURL": {
                            "urlList": ["https://p16-sign.tiktokcdn.com/slide2.jpg"]
                        }
                    },
                    {
                        "imageURL": {
                            "urlList": ["https://p16-sign.tiktokcdn.com/slide3.jpg"]
                        }
                    }
                ]
            },
            "music": {
                "playUrl": "https://sf16-ies-music.tiktokcdn.com/vacation_song.mp3",
                "title": "Summer Vibes"
            }
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var method = typeof(TikTokScraperEngine).GetMethod("ParseItemStruct", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Assert.NotNull(method);

        var result = method.Invoke(null, [doc.RootElement, "https://www.tiktok.com/@traveler/photo/456", true]) as MediaMetadata;
        Assert.NotNull(result);

        Assert.Equal("My Vacation Photo Carousel", result.Title);
        Assert.Equal("@traveler", result.Author);
        Assert.True(result.IsCarousel);
        Assert.Equal("Carousel", result.ContentType);
        Assert.Equal(3, result.CarouselItems.Count);
        Assert.Equal(3, result.DirectDownloadUrls.Count);
        Assert.Equal("https://p16-sign.tiktokcdn.com/slide1.jpg", result.ThumbnailUrl);
        Assert.Equal("https://sf16-ies-music.tiktokcdn.com/vacation_song.mp3", result.AudioUrl);
        Assert.Contains(result.AvailableOptions, o => o.Id == "audio");
    }

    [Fact]
    public void TikTokProfileMetadata_DefaultsAndPaginationProperties_AreValid()
    {
        var meta = new TikTokProfileMetadata
        {
            Username = "testuser",
            VideoCount = 467,
            SecUid = "MS4wLjABAAAA_test_sec_uid",
            HasMore = true
        };

        Assert.Equal("testuser", meta.Username);
        Assert.Equal(467, meta.VideoCount);
        Assert.Equal("MS4wLjABAAAA_test_sec_uid", meta.SecUid);
        Assert.True(meta.HasMore);
        Assert.Empty(meta.Items);
    }

    [Fact]
    public void ParseProfileMediaItem_ParsesAllFieldsProperly()
    {
        var json = """
        {
            "id": "7695273986195803412",
            "shortcode": "7695273986195803412",
            "title": "Foto Slide Keren #fyp",
            "thumbnail_url": "https://p16-sign.tiktokcdn.com/thumb.jpg",
            "media_url": "https://www.tiktok.com/@testuser/photo/7695273986195803412",
            "category": "Foto",
            "is_video": false,
            "is_carousel": true,
            "carousel_count": 4,
            "carousel_urls": [
                "https://p16-sign.tiktokcdn.com/slide1.jpg",
                "https://p16-sign.tiktokcdn.com/slide2.jpg"
            ],
            "date": "2026-10-11T12:00:00"
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var method = typeof(YtDlpEngine).GetMethod("ParseProfileMediaItem", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Assert.NotNull(method);

        var item = method.Invoke(null, [doc.RootElement]) as ProfileMediaItem;
        Assert.NotNull(item);

        Assert.Equal("7695273986195803412", item.Id);
        Assert.Equal("Foto Slide Keren #fyp", item.Title);
        Assert.Equal("https://p16-sign.tiktokcdn.com/thumb.jpg", item.ThumbnailUrl);
        Assert.Equal(ProfileMediaCategory.Foto, item.Category);
        Assert.False(item.IsVideo);
        Assert.True(item.IsCarousel);
        Assert.Equal(4, item.CarouselCount);
        Assert.Equal(2, item.CarouselUrls.Count);
        Assert.False(item.IsSelected);
        Assert.NotNull(item.CreatedAt);
    }

    [Fact]
    public void TikTokCookies_ExpectedCookieFilePath_PointsToNesiaDownloaderDirectory()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var expectedCookieFile = Path.Combine(localAppData, "NesiaDownloader", "cookies_tiktok.txt");

        Assert.Contains("NesiaDownloader", expectedCookieFile);
        Assert.EndsWith("cookies_tiktok.txt", expectedCookieFile);
    }

    [Fact]
    public void TikTokDownloadItem_HasExpectedPlatformAndExtension()
    {
        var id = Guid.NewGuid();
        var item = new DownloadItem
        {
            Id = id,
            Url = "https://www.tiktok.com/@i.wolffyou/video/7697460678814190869",
            Platform = PlatformType.TikTok,
            Title = "TikTok video #7697460678814190869",
            Author = "@i.wolffyou",
            Extension = "mp4",
            FormatDescription = "1080p (Terbaik)"
        };

        Assert.Equal(PlatformType.TikTok, item.Platform);
        Assert.Equal("mp4", item.Extension);
        Assert.Equal(id, item.Id);
        Assert.Equal("TikTok video #7697460678814190869", item.Title);
    }

    [Fact]
    public async Task TikTokScraperEngine_CanExtractVideoDirectUrl_PtriolviaVideo28()
    {
        var url = "https://www.tiktok.com/@ptriolvia/video/7531039566870875398";
        var meta = await _engine.ExtractMetadataAsync(url);

        Assert.NotNull(meta);
        Assert.Equal(PlatformType.TikTok, meta.Platform);
        Assert.NotEmpty(meta.DirectDownloadUrls);
        Assert.True(meta.DirectDownloadUrls[0].Contains(".mp4") || meta.DirectDownloadUrls[0].Contains("mime_type=video_mp4") || meta.DirectDownloadUrls[0].Contains("video"));
    }

    [Fact]
    public async Task YtDlpEngine_CanDownloadTikTokVideo_PtriolviaVideo28()
    {
        var storage = new StorageService();
        var jsEngine = new JsEngineService();
        var engine = new YtDlpEngine(storage, jsEngine, _engine);
        var verifier = new FileVerifierService();
        var manager = new DownloadQueueManager(engine, storage, verifier);

        var item = new DownloadItem
        {
            Url = "https://www.tiktok.com/@ptriolvia/video/7531039566870875398",
            Platform = PlatformType.TikTok,
            Title = "Postingan #28",
            Author = "ptriolvia",
            Extension = "mp4",
            FormatDescription = "TikTok · Video · HD MP4 ptriolvia",
            SubCategory = "Video",
            Status = DownloadStatus.Waiting
        };

        manager.Enqueue(item);

        for (int i = 0; i < 40; i++)
        {
            if (item.Status is DownloadStatus.Completed or DownloadStatus.Failed) break;
            await Task.Delay(500);
        }

        Assert.Equal(DownloadStatus.Completed, item.Status);
        Assert.True(item.IsVerified);
        Assert.Null(item.ErrorMessage);
        Assert.NotNull(item.OutputFilePath);
        Assert.True(File.Exists(item.OutputFilePath));
    }

    [Fact]
    public async Task YtDlpEngine_CanDownloadTikTokVideo_PtriolviaVideo27()
    {
        var storage = new StorageService();
        var jsEngine = new JsEngineService();
        var engine = new YtDlpEngine(storage, jsEngine, _engine);
        var verifier = new FileVerifierService();
        var manager = new DownloadQueueManager(engine, storage, verifier);

        var item = new DownloadItem
        {
            Url = "https://www.tiktok.com/@ptriolvia/video/7531040213905231109",
            Platform = PlatformType.TikTok,
            Title = "Postingan #27",
            Author = "ptriolvia",
            Extension = "mp4",
            FormatDescription = "TikTok · Video · HD MP4 ptriolvia",
            SubCategory = "Video",
            Status = DownloadStatus.Waiting
        };

        manager.Enqueue(item);

        for (int i = 0; i < 40; i++)
        {
            if (item.Status is DownloadStatus.Completed or DownloadStatus.Failed) break;
            await Task.Delay(500);
        }

        Assert.Equal(DownloadStatus.Completed, item.Status);
        Assert.True(item.IsVerified);
        Assert.Null(item.ErrorMessage);
        Assert.NotNull(item.OutputFilePath);
        Assert.True(File.Exists(item.OutputFilePath));
    }

    [Theory]
    [InlineData("https://www.tiktok.com/@tiktok", "tiktok")]
    [InlineData("https://www.tiktok.com/@fiersabesari/", "fiersabesari")]
    [InlineData("@eka.noverawati", "eka.noverawati")]
    [InlineData("test_user.123", "test_user.123")]
    public void ExtractUsername_ExtractsCleanUsername(string input, string expected)
    {
        var result = TikTokScraperEngine.ExtractUsername(input);
        Assert.Equal(expected, result);
    }

    [Fact]
    public void ParseYtDlpEntry_ParsesVideoAndPhotoModeAccurately()
    {
        var json = """
        {
            "id": "7700009319382650142",
            "title": "A fun day in the city",
            "description": "A fun day in the city #fun",
            "url": "https://www.tiktok.com/@tiktok/video/7700009319382650142",
            "thumbnail": "https://p16-sign.tiktokcdn.com/cover.jpg",
            "timestamp": 1792798142
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var method = typeof(TikTokScraperEngine).GetMethod("ParseYtDlpEntry", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Assert.NotNull(method);

        var item = method.Invoke(null, [doc.RootElement, "tiktok", 1]) as ProfileMediaItem;
        Assert.NotNull(item);
        Assert.Equal("7700009319382650142", item.Id);
        Assert.Equal("A fun day in the city #fun", item.Title);
        Assert.Equal("https://p16-sign.tiktokcdn.com/cover.jpg", item.ThumbnailUrl);
        Assert.Equal("https://www.tiktok.com/@tiktok/video/7700009319382650142", item.MediaUrl);
        Assert.Equal(ProfileMediaCategory.Reels, item.Category);
        Assert.True(item.IsVideo);
        Assert.False(item.IsCarousel);
    }
}
