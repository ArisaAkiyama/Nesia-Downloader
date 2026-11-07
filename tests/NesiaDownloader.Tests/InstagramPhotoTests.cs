using NesiaDownloader.Models;
using NesiaDownloader.Services;
using Xunit;

namespace NesiaDownloader.Tests;

public class InstagramPhotoTests
{
    [Fact]
    public void DecodeHtmlAndUnicodeEntities_DecodesMathematicalBoldScriptAndQuotes()
    {
        // Sample from actual Instagram post DePP0X7mitL title:
        // "&#x1d4f8;&#x1d4f9;&#x1d4f2; on Instagram: &quot;aku kembali&quot;"
        var raw = "&#x1d4f8;&#x1d4f9;&#x1d4f2; on Instagram: &quot;aku kembali&quot;";
        var decoded = JsEngineService.DecodeHtmlAndUnicodeEntities(raw);

        Assert.Equal("𝓸𝓹𝓲 on Instagram: \"aku kembali\"", decoded);
    }

    [Fact]
    public void ParsePostMetadataFromJson_Extracts8SlideCarousel_WithImgIndexPreselection()
    {
        var json = """
        {
            "success": true,
            "shortcode": "DePP0X7mitL",
            "title": "&#x1d4f8;&#x1d4f9;&#x1d4f2; on Instagram: &quot;aku kembali&quot;",
            "author": "@opi_official",
            "is_video": false,
            "thumbnail_url": "https://cdn.instagram.com/slide1_1080p.jpg",
            "content_type": "Carousel",
            "is_carousel": true,
            "carousel_items": [
                { "index": 1, "thumbnail_url": "https://cdn.instagram.com/slide1_thumb.jpg", "media_url": "https://cdn.instagram.com/slide1_1080p.jpg", "is_video": false, "is_selected": true },
                { "index": 2, "thumbnail_url": "https://cdn.instagram.com/slide2_thumb.jpg", "media_url": "https://cdn.instagram.com/slide2_1080p.jpg", "is_video": false, "is_selected": true },
                { "index": 3, "thumbnail_url": "https://cdn.instagram.com/slide3_thumb.jpg", "media_url": "https://cdn.instagram.com/slide3_1080p.jpg", "is_video": false, "is_selected": true },
                { "index": 4, "thumbnail_url": "https://cdn.instagram.com/slide4_thumb.jpg", "media_url": "https://cdn.instagram.com/slide4_1080p.jpg", "is_video": false, "is_selected": true },
                { "index": 5, "thumbnail_url": "https://cdn.instagram.com/slide5_thumb.jpg", "media_url": "https://cdn.instagram.com/slide5_1080p.jpg", "is_video": false, "is_selected": true },
                { "index": 6, "thumbnail_url": "https://cdn.instagram.com/slide6_thumb.jpg", "media_url": "https://cdn.instagram.com/slide6_1080p.jpg", "is_video": false, "is_selected": true },
                { "index": 7, "thumbnail_url": "https://cdn.instagram.com/slide7_thumb.jpg", "media_url": "https://cdn.instagram.com/slide7_1080p.jpg", "is_video": false, "is_selected": true },
                { "index": 8, "thumbnail_url": "https://cdn.instagram.com/slide8_thumb.jpg", "media_url": "https://cdn.instagram.com/slide8_1080p.jpg", "is_video": false, "is_selected": true }
            ],
            "download_urls": [
                "https://cdn.instagram.com/slide1_1080p.jpg",
                "https://cdn.instagram.com/slide2_1080p.jpg",
                "https://cdn.instagram.com/slide3_1080p.jpg",
                "https://cdn.instagram.com/slide4_1080p.jpg",
                "https://cdn.instagram.com/slide5_1080p.jpg",
                "https://cdn.instagram.com/slide6_1080p.jpg",
                "https://cdn.instagram.com/slide7_1080p.jpg",
                "https://cdn.instagram.com/slide8_1080p.jpg"
            ]
        }
        """;

        var urlWithIndex = "https://www.instagram.com/p/DePP0X7mitL/?img_index=2";
        var meta = JsEngineService.ParsePostMetadataFromJson(json, urlWithIndex);

        Assert.NotNull(meta);
        Assert.True(meta.IsCarousel);
        Assert.Equal(8, meta.CarouselItems.Count);
        Assert.Equal(8, meta.DirectDownloadUrls.Count);
        Assert.Equal("https://cdn.instagram.com/slide2_thumb.jpg", meta.ThumbnailUrl);
        Assert.Equal("𝓸𝓹𝓲 on Instagram: \"aku kembali\"", meta.Title);
        Assert.Equal("@opi_official", meta.Author);
    }
    [Fact]
    public void MediaMetadata_SupportsInstagramPhotoAndCarouselProperties()
    {
        var meta = new MediaMetadata
        {
            Url = "https://www.instagram.com/p/DeOAiC5FI2f/",
            Platform = PlatformType.Instagram,
            Title = "Pas pertama kali ngeliat karakter Rose...",
            Author = "@otaku_anime_indonesia",
            ContentType = "Postingan",
            IsCarousel = false,
            SelectedFormat = "Foto",
            SelectedQuality = "Terbaik (Resolusi Asli)",
            DirectDownloadUrls = ["https://instagram.fkno3-1.fna.fbcdn.net/sample.jpg"]
        };

        Assert.Equal(PlatformType.Instagram, meta.Platform);
        Assert.Equal("Postingan", meta.ContentType);
        Assert.False(meta.IsCarousel);
        Assert.Equal("Foto", meta.SelectedFormat);
        Assert.Single(meta.DirectDownloadUrls);
    }

    [Fact]
    public void CarouselMediaItem_CanBeToggledAndTracked()
    {
        var meta = new MediaMetadata
        {
            Platform = PlatformType.Instagram,
            ContentType = "Carousel",
            IsCarousel = true,
            CarouselItems =
            [
                new CarouselMediaItem { Index = 1, MediaUrl = "https://url1.jpg", IsSelected = true },
                new CarouselMediaItem { Index = 2, MediaUrl = "https://url2.jpg", IsSelected = true },
                new CarouselMediaItem { Index = 3, MediaUrl = "https://url3.jpg", IsSelected = false }
            ]
        };

        Assert.True(meta.IsCarousel);
        Assert.Equal(3, meta.CarouselItems.Count);
        Assert.Equal(2, meta.CarouselItems.Count(i => i.IsSelected));

        // Toggle selection
        meta.CarouselItems[2].IsSelected = true;
        Assert.Equal(3, meta.CarouselItems.Count(i => i.IsSelected));
    }

    [Fact]
    public void DownloadItem_SupportsDirectDownloadUrlsForOriginalImages()
    {
        var item = new DownloadItem
        {
            Url = "https://www.instagram.com/p/DeOAiC5FI2f/",
            Platform = PlatformType.Instagram,
            Title = "Rose Anime Character",
            Extension = "jpg",
            FormatDescription = "Instagram · JPG · Terbaik (Resolusi Asli)",
            DirectDownloadUrls = ["https://cdn.instagram.com/original_1080p.jpg"]
        };

        Assert.Single(item.DirectDownloadUrls);
        Assert.Equal("jpg", item.Extension);
        Assert.Equal(DownloadStatus.Waiting, item.Status);
    }

    [Fact]
    public async Task YtDlpEngine_CanExtractInstagramCarousel_DeMn1buksWt()
    {
        var storage = new NesiaDownloader.Services.StorageService();
        var jsEngine = new NesiaDownloader.Services.JsEngineService();
        var engine = new NesiaDownloader.Services.YtDlpEngine(storage, jsEngine);
        var meta = await engine.GetMetadataAsync("https://www.instagram.com/p/DeMn1buksWt/", PlatformType.Instagram);
        Assert.NotNull(meta);
        Assert.True(meta.IsCarousel);
        Assert.NotEmpty(meta.CarouselItems);
        Assert.False(string.IsNullOrWhiteSpace(meta.ThumbnailUrl));
        Assert.Equal(meta.CarouselItems[0].ThumbnailUrl, meta.ThumbnailUrl);

        var imgCache = new NesiaDownloader.Services.ImageCacheService();
        var base64 = await imgCache.GetBase64DataUrlAsync(meta.ThumbnailUrl);
        Assert.NotNull(base64);
        Assert.StartsWith("data:image/", base64);
    }

    [Fact]
    public async Task JsEngineService_CanExtractInstagramSinglePost_DeOAiC5FI2f()
    {
        var jsEngine = new NesiaDownloader.Services.JsEngineService();
        var meta = await jsEngine.ExtractInstagramPostAsync("https://www.instagram.com/p/DeOAiC5FI2f/");
        Assert.NotNull(meta);
        Assert.Equal(PlatformType.Instagram, meta.Platform);
        Assert.Contains("Rose", meta.Title);
        Assert.Contains("otaku_anime_indonesia", meta.Author);
        Assert.NotEmpty(meta.DirectDownloadUrls);
        Assert.False(meta.IsCarousel);
        Assert.False(string.IsNullOrEmpty(meta.ThumbnailUrl));
    }

    [Fact]
    public async Task YtDlpEngine_CanExtractInstagramShareLink_WithoutBeingTreatedAsProfile()
    {
        var storage = new NesiaDownloader.Services.StorageService();
        var jsEngine = new NesiaDownloader.Services.JsEngineService();
        var engine = new NesiaDownloader.Services.YtDlpEngine(storage, jsEngine);
        var meta = await engine.GetMetadataAsync("https://www.instagram.com/share/p/DeOAiC5FI2f/", PlatformType.Instagram);
        Assert.NotNull(meta);
        Assert.Equal(PlatformType.Instagram, meta.Platform);
        Assert.Contains("otaku_anime_indonesia", meta.Author);
        Assert.NotEmpty(meta.DirectDownloadUrls);
    }

    [Fact]
    public async Task JsEngineService_CanExtractInstagramStory_irfan_riaspengantin()
    {
        var storage = new NesiaDownloader.Services.StorageService();
        var sessionId = storage.GetSettings().InstagramSessionId;
        var jsEngine = new NesiaDownloader.Services.JsEngineService();
        var meta = await jsEngine.ExtractInstagramPostAsync(
            "https://www.instagram.com/stories/irfan_riaspengantin/4005332887960376048/", 
            sessionId);

        Assert.NotNull(meta);
        Assert.Equal(PlatformType.Instagram, meta.Platform);
        Assert.Contains("irfan_riaspengantin", meta.Author);
        Assert.NotEmpty(meta.DirectDownloadUrls);
        Assert.Equal("Story", meta.ContentType);
        Assert.Equal("Video", meta.SelectedFormat);
    }
}
