using System.IO;
using System.Net.Http;
using NesiaDownloader.Models;
using NesiaDownloader.Services;
using Xunit;

namespace NesiaDownloader.Tests;

public class InstagramProfileTests
{
    [Fact]
    public void ProfileMediaItem_CategoryMapping_IsAccurate()
    {
        var foto = new ProfileMediaItem { Category = ProfileMediaCategory.Foto, Shortcode = "abc1" };
        var reel = new ProfileMediaItem { Category = ProfileMediaCategory.Reels, Shortcode = "abc2" };
        var story = new ProfileMediaItem { Category = ProfileMediaCategory.Story, Shortcode = "abc3" };
        var highlight = new ProfileMediaItem { Category = ProfileMediaCategory.Highlight, Shortcode = "abc4" };

        Assert.Equal("Foto", foto.CategoryName);
        Assert.Equal("Reels", reel.CategoryName);
        Assert.Equal("Story", story.CategoryName);
        Assert.Equal("Highlight", highlight.CategoryName);
    }

    [Fact]
    public void InstagramProfileMetadata_CanAggregateItemsByCategory()
    {
        var profile = new InstagramProfileMetadata
        {
            Username = "kiadawiyaa",
            FullName = "Kia Dawiya",
            FollowersCount = 12500,
            FollowingCount = 450,
            PostsCount = 88,
            Items =
            [
                new ProfileMediaItem { Id = "1", Category = ProfileMediaCategory.Foto, IsSelected = true },
                new ProfileMediaItem { Id = "2", Category = ProfileMediaCategory.Foto, IsSelected = true },
                new ProfileMediaItem { Id = "3", Category = ProfileMediaCategory.Reels, IsSelected = true },
                new ProfileMediaItem { Id = "4", Category = ProfileMediaCategory.Story, IsSelected = false },
                new ProfileMediaItem { Id = "5", Category = ProfileMediaCategory.Highlight, IsSelected = true }
            ]
        };

        Assert.Equal(5, profile.Items.Count);
        Assert.Equal(2, profile.Items.Count(i => i.Category == ProfileMediaCategory.Foto));
        Assert.Equal(1, profile.Items.Count(i => i.Category == ProfileMediaCategory.Reels));
        Assert.Equal(1, profile.Items.Count(i => i.Category == ProfileMediaCategory.Story));
        Assert.Equal(1, profile.Items.Count(i => i.Category == ProfileMediaCategory.Highlight));
        Assert.Equal(4, profile.Items.Count(i => i.IsSelected));
    }

    [Fact]
    public void DownloadItem_InstagramSubCategory_GeneratesOrganizedPath()
    {
        var storage = new StorageService();
        var baseDir = storage.GetSettings().DownloadFolderPath;

        var downloadItem = new DownloadItem
        {
            Platform = PlatformType.Instagram,
            Author = "kiadawiyaa",
            SubCategory = "Foto",
            Title = "kiadawiyaa - Foto - C312345",
            Url = "https://instagram.com/sample.jpg"
        };

        var jsEngine = new JsEngineService();
        var engine = new YtDlpEngine(storage, jsEngine);
        // Reflection test on private GetDestinationDirectory
        var method = typeof(YtDlpEngine).GetMethod("GetDestinationDirectory", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.NotNull(method);

        var destination = method.Invoke(engine, [downloadItem]) as string;
        Assert.NotNull(destination);

        var expectedPath = System.IO.Path.Combine(baseDir, "Instagram", "@kiadawiyaa", "Foto");
        Assert.Equal(expectedPath, destination);
    }

    [Fact]
    public void DownloadItem_InstagramHighlightAlbumSubCategory_GeneratesNestedPath()
    {
        var storage = new StorageService();
        var baseDir = storage.GetSettings().DownloadFolderPath;

        var downloadItem = new DownloadItem
        {
            Platform = PlatformType.Instagram,
            Author = "selvi.danisa",
            SubCategory = "Highlight\\college",
            Title = "selvi.danisa - Highlight - college - C312345",
            Url = "https://instagram.com/sample.mp4"
        };

        var jsEngine = new JsEngineService();
        var engine = new YtDlpEngine(storage, jsEngine);
        var method = typeof(YtDlpEngine).GetMethod("GetDestinationDirectory", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.NotNull(method);

        var destination = method.Invoke(engine, [downloadItem]) as string;
        Assert.NotNull(destination);

        var expectedPath = System.IO.Path.Combine(baseDir, "Instagram", "@selvi.danisa", "Highlight", "college");
        Assert.Equal(expectedPath, destination);
    }

    [Fact]
    public async Task YtDlpEngine_CanExtractProfileAndItems()
    {
        var storage = new StorageService();
        var jsEngine = new JsEngineService();
        var engine = new YtDlpEngine(storage, jsEngine);

        var profileMeta = await engine.GetInstagramProfileMetadataAsync("kiadawiyaa");
        Assert.NotNull(profileMeta);
        Assert.Contains("kiadawiyaa", profileMeta.Username, StringComparison.OrdinalIgnoreCase);
        Assert.NotEmpty(profileMeta.Items);
        Assert.True(profileMeta.Items.Count > 0);
        Assert.NotEmpty(profileMeta.Items[0].MediaUrl);
        Assert.NotEmpty(profileMeta.Items[0].ThumbnailUrl);

        var carousels = profileMeta.Items.Where(i => i.IsCarousel).ToList();
        Assert.NotEmpty(carousels);
        Assert.True(carousels[0].CarouselUrls.Count > 1);

        var reels = profileMeta.Items.Where(i => i.Category == ProfileMediaCategory.Reels).ToList();
        Assert.NotEmpty(reels);
    }

    [Fact]
    public async Task YtDlpEngine_CanExtractZaraClaristaa_WithFotoAndReels()
    {
        var storage = new StorageService();
        var jsEngine = new JsEngineService();
        var engine = new YtDlpEngine(storage, jsEngine);

        var profileMeta = await engine.GetInstagramProfileMetadataAsync("zaraclaristaa");
        Assert.NotNull(profileMeta);
        var fotoCount = profileMeta.Items.Count(i => i.Category == ProfileMediaCategory.Foto);
        var hlCount = profileMeta.Items.Count(i => i.Category == ProfileMediaCategory.Highlight);
        var storyCount = profileMeta.Items.Count(i => i.Category == ProfileMediaCategory.Story);
        Console.WriteLine($"[YtDlpEngine ZaraClaristaa] Total: {profileMeta.Items.Count}, Foto: {fotoCount}, Stories: {storyCount}, Highlights: {hlCount}");
        Assert.True(fotoCount > 0, $"Expected Foto > 0, but got {fotoCount}");
    }

    [Fact]
    public async Task JsEngineService_CanExtractProfileAndHighlights()
    {
        var storage = new StorageService();
        var sessionId = storage.GetSettings().InstagramSessionId;
        var jsEngine = new JsEngineService();

        var profileMeta = await jsEngine.ExtractInstagramProfileAsync("kiadawiyaa", sessionId);
        Assert.NotNull(profileMeta);
        Assert.Contains("kiadawiyaa", profileMeta.Username, StringComparison.OrdinalIgnoreCase);
        Assert.NotEmpty(profileMeta.Items);

        var highlights = profileMeta.Items.Where(i => i.Category == ProfileMediaCategory.Highlight).ToList();
        Assert.NotEmpty(highlights);
        Assert.NotEmpty(highlights[0].ThumbnailUrl);
        Assert.NotEmpty(highlights[0].MediaUrl);
    }

    [Fact]
    public async Task JsEngineService_CanExtractZaraClaristaaProfileAndFeed()
    {
        var storage = new StorageService();
        var sessionId = storage.GetSettings().InstagramSessionId;
        var jsEngine = new JsEngineService();

        var profileMeta = await jsEngine.ExtractInstagramProfileAsync("zaraclaristaa", sessionId);
        Assert.NotNull(profileMeta);
        var fotoCount = profileMeta.Items.Count(i => i.Category == ProfileMediaCategory.Foto);
        var reelsCount = profileMeta.Items.Count(i => i.Category == ProfileMediaCategory.Reels);
        var storyCount = profileMeta.Items.Count(i => i.Category == ProfileMediaCategory.Story);
        var hlCount = profileMeta.Items.Count(i => i.Category == ProfileMediaCategory.Highlight);
        Console.WriteLine($"[ZaraClaristaa Result] Total: {profileMeta.Items.Count}, Foto: {fotoCount}, Reels: {reelsCount}, Stories: {storyCount}, Highlights: {hlCount}");
        Assert.True(fotoCount > 0, $"Expected Foto > 0, but got {fotoCount}");
    }

    [Fact]
    public async Task ImageCacheService_CanDownloadAndCacheThumbnail()
    {
        var imageCache = new ImageCacheService();
        var storage = new StorageService();
        var sessionId = storage.GetSettings().InstagramSessionId;
        var jsEngine = new JsEngineService();

        var profileMeta = await jsEngine.ExtractInstagramProfileAsync("kiadawiyaa", sessionId);
        Assert.NotNull(profileMeta);
        var firstHighlight = profileMeta.Items.FirstOrDefault(i => i.Category == ProfileMediaCategory.Highlight && !string.IsNullOrWhiteSpace(i.ThumbnailUrl));
        Assert.NotNull(firstHighlight);

        await using var stream = await imageCache.GetImageStreamAsync(firstHighlight.ThumbnailUrl);
        Assert.NotNull(stream);
        Assert.True(stream.Length > 0);

        var cachedPath = imageCache.GetCachedFilePath(firstHighlight.ThumbnailUrl);
        Assert.NotNull(cachedPath);
        Assert.True(System.IO.File.Exists(cachedPath));
    }

    private readonly Xunit.Abstractions.ITestOutputHelper? _output;

    public InstagramProfileTests(Xunit.Abstractions.ITestOutputHelper? output = null)
    {
        _output = output;
    }

    [Fact]
    public async Task JsEngineService_InspectAprhlyyPostCounts()
    {
        var originalOut = Console.Out;
        using var sw = new System.IO.StringWriter();
        Console.SetOut(sw);
        try
        {
            var storage = new StorageService();
            var sessionId = storage.GetSettings().InstagramSessionId;
            Console.WriteLine($"[Diagnostic Session String]: length={sessionId?.Length}, startsWith={sessionId?.Substring(0, Math.Min(15, sessionId.Length))}");
            var jsEngine = new JsEngineService();

            var profileMeta = await jsEngine.ExtractInstagramProfileAsync("aprhlyy___", sessionId, 100);
            Assert.NotNull(profileMeta);
            var fotoCount = profileMeta.Items.Count(i => i.Category == ProfileMediaCategory.Foto);
            var reelsCount = profileMeta.Items.Count(i => i.Category == ProfileMediaCategory.Reels);
            var storyCount = profileMeta.Items.Count(i => i.Category == ProfileMediaCategory.Story);
            var hlCount = profileMeta.Items.Count(i => i.Category == ProfileMediaCategory.Highlight);
            var msg = $"[Aprhlyy Result] PostsCount: {profileMeta.PostsCount}, Items: {profileMeta.Items.Count}, Foto: {fotoCount}, Reels: {reelsCount}, Stories: {storyCount}, Highlights: {hlCount}";
            _output?.WriteLine(msg);
            _output?.WriteLine("--- Captured Logs ---");
            _output?.WriteLine(sw.ToString());

            // Pastikan seluruh 37 foto feed, 10 reels, dan 386 highlights berhasil diekstrak!
            Assert.Equal(38, profileMeta.PostsCount);
            Assert.Equal(37, fotoCount);
            Assert.True(reelsCount >= 10, $"Expected >= 10 reels, got {reelsCount}");
            Assert.True(hlCount > 300, $"Expected > 300 highlights, got {hlCount}");
        }
        catch
        {
            _output?.WriteLine("--- Captured Logs on Failure ---");
            _output?.WriteLine(sw.ToString());
            throw;
        }
        finally
        {
            Console.SetOut(originalOut);
        }
    }

    [Fact]
    public async Task JsEngineService_InspectDosyfitriyanii()
    {
        var originalOut = Console.Out;
        using var sw = new System.IO.StringWriter();
        Console.SetOut(sw);
        try
        {
            var fullCookies = await InstagramAuthService.EnsureCookiesExportedAsync();
            Console.WriteLine($"[EnsureCookiesExportedAsync Result]: length={fullCookies?.Length}, exists={System.IO.File.Exists(InstagramAuthService.DefaultCookiesFilePath)}");
            var storage = new StorageService();
            var sessionId = storage.GetSettings().InstagramSessionId;
            Console.WriteLine($"[Diagnostic Session String]: length={sessionId?.Length}, startsWith={sessionId?.Substring(0, Math.Min(15, sessionId?.Length ?? 0))}");
            var jsEngine = new JsEngineService();

            var profileMeta = await jsEngine.ExtractInstagramProfileAsync("dosyfitriyanii", sessionId, 100);
            Assert.NotNull(profileMeta);
            var fotoCount = profileMeta.Items.Count(i => i.Category == ProfileMediaCategory.Foto);
            var reelsCount = profileMeta.Items.Count(i => i.Category == ProfileMediaCategory.Reels);
            var storyCount = profileMeta.Items.Count(i => i.Category == ProfileMediaCategory.Story);
            var hlCount = profileMeta.Items.Count(i => i.Category == ProfileMediaCategory.Highlight);
            var msg = $"[Dosyfitriyanii Result] PostsCount: {profileMeta.PostsCount}, Items: {profileMeta.Items.Count}, Foto: {fotoCount}, Reels: {reelsCount}, Stories: {storyCount}, Highlights: {hlCount}";
            _output?.WriteLine(msg);
            _output?.WriteLine("--- Captured Logs ---");
            _output?.WriteLine(sw.ToString());
            Console.WriteLine(msg);

            Assert.Equal(3, profileMeta.PostsCount);
            Assert.Equal(3, fotoCount);

            var fotos = profileMeta.Items.Where(i => i.Category == ProfileMediaCategory.Foto).ToList();
            for (int f = 0; f < fotos.Count; f++)
            {
                var item = fotos[f];
                Console.WriteLine($"[Foto #{f + 1}] Shortcode: {item.Shortcode}, Title: {item.Title}, IsCarousel: {item.IsCarousel}, CarouselCount: {item.CarouselCount}, Thumb: {item.ThumbnailUrl?.Substring(0, Math.Min(60, item.ThumbnailUrl?.Length ?? 0))}...");
                Assert.False(string.IsNullOrWhiteSpace(item.Shortcode));
                Assert.False(string.IsNullOrWhiteSpace(item.ThumbnailUrl));
                Assert.False(string.IsNullOrWhiteSpace(item.MediaUrl));
            }
        }
        catch
        {
            _output?.WriteLine("--- Captured Logs on Failure ---");
            _output?.WriteLine(sw.ToString());
            throw;
        }
        finally
        {
            Console.SetOut(originalOut);
        }
    }

    [Fact]
    public async Task DownloadQueueManager_CanDownloadAndVerifyDosyfitriyaniiCu9nWsvvCarousel()
    {
        await InstagramAuthService.EnsureCookiesExportedAsync();
        var storage = new StorageService();
        var sessionId = storage.GetSettings().InstagramSessionId;
        var jsEngine = new JsEngineService();

        var profileMeta = await jsEngine.ExtractInstagramProfileAsync("dosyfitriyanii", sessionId, 100);
        Assert.NotNull(profileMeta);

        var cu9Item = profileMeta.Items.FirstOrDefault(i => i.Shortcode.Contains("Cu9nWsvv"));
        Assert.NotNull(cu9Item);
        Assert.True(cu9Item.IsCarousel);
        Assert.Equal(3, cu9Item.CarouselUrls.Count);

        var downloadItem = new DownloadItem
        {
            Url = cu9Item.MediaUrl,
            Platform = PlatformType.Instagram,
            Title = $"dosyfitriyanii - Foto - {cu9Item.Shortcode}",
            Author = "dosyfitriyanii",
            ThumbnailUrl = cu9Item.ThumbnailUrl,
            FormatDescription = $"Instagram · Carousel ({cu9Item.CarouselUrls.Count} Berkas) · 1080p @dosyfitriyanii",
            Extension = "jpg",
            SubCategory = "Foto",
            DirectDownloadUrls = cu9Item.CarouselUrls,
            IsCarousel = true,
            Status = DownloadStatus.Waiting
        };

        var engine = new YtDlpEngine(storage, jsEngine);
        var verifier = new FileVerifierService();
        var manager = new DownloadQueueManager(engine, storage, verifier);

        manager.Enqueue(downloadItem);

        // Wait for download and verification to complete
        for (int i = 0; i < 40; i++)
        {
            if (downloadItem.Status is DownloadStatus.Completed or DownloadStatus.Failed) break;
            await Task.Delay(500);
        }

        Assert.Equal(DownloadStatus.Completed, downloadItem.Status);
        Assert.True(downloadItem.IsVerified);
        Assert.Null(downloadItem.ErrorMessage);
        Assert.Equal("webp", downloadItem.Extension);
        Assert.NotNull(downloadItem.OutputFilePath);
        Assert.EndsWith(".webp", downloadItem.OutputFilePath);
        Assert.True(File.Exists(downloadItem.OutputFilePath));
    }

    [Fact]
    public async Task InspectEkaNoverawatiInBrowser()
    {
        var originalOut = Console.Out;
        using var sw = new System.IO.StringWriter();
        Console.SetOut(sw);
        try
        {
            var cookies = await InstagramAuthService.EnsureCookiesExportedAsync();
            Console.WriteLine($"[Eka Test] Exported cookies len: {cookies?.Length ?? 0}, hasSessionid: {cookies?.Contains("sessionid=") ?? false}");
            var jsEngine = new JsEngineService();
            var meta = await jsEngine.ExtractInstagramProfileAsync("eka.noverawati", cookies, 50);
            Assert.NotNull(meta);
            var foto = meta.Items.Count(i => i.Category == ProfileMediaCategory.Foto);
            var reels = meta.Items.Count(i => i.Category == ProfileMediaCategory.Reels);
            var stories = meta.Items.Count(i => i.Category == ProfileMediaCategory.Story);
            var highlights = meta.Items.Count(i => i.Category == ProfileMediaCategory.Highlight);
            var summary = $"[Eka Summary] User={meta.Username} Posts={meta.PostsCount} Followers={meta.FollowersCount} Foto={foto} Reels={reels} Stories={stories} Highlights={highlights}";
            Console.WriteLine(summary);
            _output?.WriteLine(summary);
            Assert.True(highlights > 0, $"Expected highlights > 0, got {highlights}");
        }
        finally
        {
            Console.SetOut(originalOut);
        }
    }

    [Fact]
    public async Task InspectDwitikamurviInBrowser()
    {
        var hasActiveSession = InstagramAuthService.HasActiveWebViewSession();
        var dirExists = Directory.Exists(InstagramAuthService.WebViewProfileDirectory);
        var exported = await InstagramAuthService.EnsureCookiesExportedAsync();
        Console.WriteLine($"[Test] HasActiveWebViewSession: {hasActiveSession}, DirExists: {dirExists}, ExportedCookiesLen: {exported?.Length ?? 0}");

        var rawJson = await InstagramAuthService.ExtractProfileInBrowserJsAsync("dwitikamurvi", 20);
        Assert.NotNull(rawJson);
        File.WriteAllText("dwitikamurvi_debug.json", rawJson);

        using var doc = System.Text.Json.JsonDocument.Parse(rawJson);
        if (doc.RootElement.TryGetProperty("debug_logs", out var dlogs))
        {
            Console.WriteLine("[DEBUG LOGS from InBrowserJS]:");
            foreach (var log in dlogs.EnumerateArray())
            {
                Console.WriteLine("  " + log.GetString());
            }
        }

        var meta = JsEngineService.ParseProfileMetadataFromJson(rawJson);
        Assert.NotNull(meta);
        var hlItems = meta.Items.Where(i => i.Category == ProfileMediaCategory.Highlight).ToList();
        var albums = hlItems.GroupBy(i => i.AlbumTitle).Select(g => $"{g.Key} ({g.Count()})").ToList();
        Console.WriteLine($"[Test] Found {hlItems.Count} highlight items across {albums.Count} albums:");
        foreach (var a in albums) Console.WriteLine($" - {a}");
        File.WriteAllText("dwitikamurvi_albums.txt", string.Join("\n", albums));

        var albumIds = hlItems.GroupBy(i => i.AlbumId).Select(g => $"{g.Key} -> {g.First().AlbumTitle} ({g.Count()} items)").ToList();
        Console.WriteLine($"[Test] Unique Album IDs count: {albumIds.Count}:");
        foreach (var id in albumIds) Console.WriteLine($" * {id}");

        Assert.True(albums.Count >= 10, $"Expected >= 10 highlight albums, got {albums.Count}");
        Assert.Contains(meta.Items, i => i.AlbumTitle != null && i.AlbumTitle.Contains("My self first"));
        Assert.Contains(meta.Items, i => i.AlbumTitle != null && i.AlbumTitle.Contains("Low exposure"));
        Assert.True(hlItems.Count > 500, $"Expected > 500 highlight items, got {hlItems.Count}");
    }
}
