using NesiaDownloader.Models;
using NesiaDownloader.Services;
using Xunit;

namespace NesiaDownloader.Tests;

public class XExtractorTests
{
    [Fact]
    public void MediaMetadata_SupportsXPhotoAndCarouselProperties()
    {
        var meta = new MediaMetadata
        {
            Url = "https://x.com/TheEllenShow/status/440322224407314432",
            Platform = PlatformType.X,
            Title = "If only Bradley's arm was longer. Best photo ever. #oscars",
            Author = "@TheEllenShow",
            ContentType = "Foto",
            IsCarousel = false,
            SelectedFormat = "Foto",
            SelectedQuality = "Terbaik (Resolusi Asli)",
            DirectDownloadUrls = ["https://pbs.twimg.com/media/BhxWutnCEAAtEQ6.jpg?name=orig"]
        };

        Assert.Equal(PlatformType.X, meta.Platform);
        Assert.Equal("Foto", meta.ContentType);
        Assert.False(meta.IsCarousel);
        Assert.Equal("Foto", meta.SelectedFormat);
        Assert.Single(meta.DirectDownloadUrls);
    }

    [Fact]
    public void CarouselMediaItem_SupportsXMultiPhotoGallery()
    {
        var meta = new MediaMetadata
        {
            Url = "https://x.com/nasa/status/1234567890",
            Platform = PlatformType.X,
            ContentType = "Carousel",
            IsCarousel = true,
            CarouselItems =
            [
                new CarouselMediaItem { Index = 1, MediaUrl = "https://pbs.twimg.com/media/img1.jpg?name=orig", ThumbnailUrl = "https://pbs.twimg.com/media/img1.jpg?name=orig", IsSelected = true },
                new CarouselMediaItem { Index = 2, MediaUrl = "https://pbs.twimg.com/media/img2.jpg?name=orig", ThumbnailUrl = "https://pbs.twimg.com/media/img2.jpg?name=orig", IsSelected = true },
                new CarouselMediaItem { Index = 3, MediaUrl = "https://pbs.twimg.com/media/img3.jpg?name=orig", ThumbnailUrl = "https://pbs.twimg.com/media/img3.jpg?name=orig", IsSelected = false },
                new CarouselMediaItem { Index = 4, MediaUrl = "https://pbs.twimg.com/media/img4.jpg?name=orig", ThumbnailUrl = "https://pbs.twimg.com/media/img4.jpg?name=orig", IsSelected = false }
            ]
        };

        Assert.True(meta.IsCarousel);
        Assert.Equal(4, meta.CarouselItems.Count);
        Assert.Equal(2, meta.CarouselItems.Count(i => i.IsSelected));

        // Toggle selection
        meta.CarouselItems[2].IsSelected = true;
        Assert.Equal(3, meta.CarouselItems.Count(i => i.IsSelected));
    }

    [Fact]
    public void DownloadItem_XAuthorDirectory_GeneratesOrganizedPath()
    {
        var storage = new StorageService();
        var baseDir = storage.GetSettings().DownloadFolderPath;

        var downloadItem = new DownloadItem
        {
            Platform = PlatformType.X,
            Author = "TheEllenShow",
            Title = "Ellen Selfie - Oscars",
            Url = "https://x.com/TheEllenShow/status/440322224407314432"
        };

        var jsEngine = new JsEngineService();
        var engine = new YtDlpEngine(storage, jsEngine);

        var method = typeof(YtDlpEngine).GetMethod("GetDestinationDirectory", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.NotNull(method);

        var destination = method.Invoke(engine, [downloadItem]) as string;
        Assert.NotNull(destination);

        var expectedPath = System.IO.Path.Combine(baseDir, "X", "@TheEllenShow");
        Assert.Equal(expectedPath, destination);
    }

    [Fact]
    public async Task YtDlpEngine_CanExtractXPhotoMetadata()
    {
        var storage = new StorageService();
        var jsEngine = new JsEngineService();
        var engine = new YtDlpEngine(storage, jsEngine);

        var meta = await engine.GetMetadataAsync("https://x.com/TheEllenShow/status/440322224407314432", PlatformType.X);
        Assert.NotNull(meta);
        Assert.Equal(PlatformType.X, meta.Platform);
        Assert.Equal("Foto", meta.SelectedFormat);
        Assert.Contains("TheEllenShow", meta.Author, StringComparison.OrdinalIgnoreCase);
        Assert.NotEmpty(meta.DirectDownloadUrls);
        Assert.Contains("pbs.twimg.com", meta.DirectDownloadUrls[0]);
    }

    [Theory]
    [InlineData("https://pbs.twimg.com/media/abc123XYZ.jpg", "https://pbs.twimg.com/media/abc123XYZ.jpg?name=orig")]
    [InlineData("https://pbs.twimg.com/media/abc123XYZ.jpg?name=small", "https://pbs.twimg.com/media/abc123XYZ.jpg?name=orig")]
    [InlineData("https://pbs.twimg.com/media/abc123XYZ.jpg?format=jpg&name=large", "https://pbs.twimg.com/media/abc123XYZ.jpg?format=jpg&name=orig")]
    [InlineData("https://example.com/other.jpg", "https://example.com/other.jpg")]
    public void XScraperEngine_FormatImageUrl_EnsuresOriginalQuality(string input, string expected)
    {
        var result = XScraperEngine.FormatImageUrl(input);
        Assert.Equal(expected, result);
    }

    [Fact]
    public async Task XScraperEngine_InProcess_ExtractsXMetadataFast()
    {
        var engine = new XScraperEngine();
        var meta = await engine.ExtractMetadataAsync("https://x.com/TheEllenShow/status/440322224407314432");

        Assert.NotNull(meta);
        Assert.Equal(PlatformType.X, meta.Platform);
        Assert.Contains("TheEllenShow", meta.Author, StringComparison.OrdinalIgnoreCase);
        Assert.NotEmpty(meta.DirectDownloadUrls);
        Assert.Contains("name=orig", meta.DirectDownloadUrls[0]);
    }
}
