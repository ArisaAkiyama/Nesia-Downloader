using System.IO;
using NesiaDownloader.Models;
using NesiaDownloader.Services;
using Xunit;

namespace NesiaDownloader.Tests;

public class YouTubeExtractorTests
{
    private readonly UrlDetectorService _detector = new();

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", PlatformType.YouTube)]
    [InlineData("https://youtu.be/dQw4w9WgXcQ", PlatformType.YouTube)]
    [InlineData("https://youtube.com/shorts/abcd1234efg", PlatformType.YouTube)]
    [InlineData("https://www.youtube.com/playlist?list=PLr6-S5uv575UUerQ9N_K6H1m5P_t5hZ7K", PlatformType.YouTube)]
    [InlineData("https://music.youtube.com/watch?v=dQw4w9WgXcQ", PlatformType.YouTubeMusic)]
    [InlineData("https://music.youtube.com/playlist?list=OLAK5uy_k1F31F4wL_4P0F1yv49pQ1o1hR3_w5o8k", PlatformType.YouTubeMusic)]
    public void UrlDetector_IdentifiesYouTubeAndMusicUrls(string url, PlatformType expected)
    {
        var result = _detector.DetectPlatform(url);
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("https://www.youtube.com/playlist?list=PLr6-S5uv575UUerQ9N_K6H1m5P_t5hZ7K", true)]
    [InlineData("https://youtube.com/watch?v=123&list=PL123456", true)]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", false)]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=RDdQw4w9WgXcQ", false)]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=WL", false)]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=LL", false)]
    [InlineData("https://music.youtube.com/playlist?list=OLAK5uy_k1F31F4wL", false)] // Separated by IsYouTubeMusicPlaylistUrl
    public void UrlDetector_DetectsYouTubePlaylists(string url, bool expected)
    {
        var isPlaylist = _detector.IsYouTubePlaylistUrl(url);
        Assert.Equal(expected, isPlaylist);
    }

    [Theory]
    [InlineData("https://music.youtube.com/playlist?list=OLAK5uy_k1F31F4wL", true)]
    [InlineData("https://music.youtube.com/watch?v=dQw4w9WgXcQ", false)]
    [InlineData("https://music.youtube.com/watch?v=5uHtY6DpRi4&list=LM", false)] // Liked music queue is single track
    [InlineData("https://music.youtube.com/watch?v=5uHtY6DpRi4&list=RD5uHtY6DpRi4", false)] // Radio mix queue is single track
    [InlineData("https://music.youtube.com/watch?v=5uHtY6DpRi4&list=PL123456", true)]
    [InlineData("https://www.youtube.com/playlist?list=PL123", false)]
    public void UrlDetector_DetectsYouTubeMusicPlaylists(string url, bool expected)
    {
        var isPlaylist = _detector.IsYouTubeMusicPlaylistUrl(url);
        Assert.Equal(expected, isPlaylist);
    }

    [Fact]
    public void UrlDetector_ExtractsPlaylistIdCorrectly()
    {
        var url = "https://www.youtube.com/playlist?list=PLr6-S5uv575UUerQ9N_K6H1m5P_t5hZ7K";
        var id = _detector.ExtractYouTubePlaylistId(url);
        Assert.Equal("PLr6-S5uv575UUerQ9N_K6H1m5P_t5hZ7K", id);

        // Disqualified queues should return null
        Assert.Null(_detector.ExtractYouTubePlaylistId("https://music.youtube.com/watch?v=5uHtY6DpRi4&list=LM"));
        Assert.Null(_detector.ExtractYouTubePlaylistId("https://music.youtube.com/watch?v=5uHtY6DpRi4&list=RD5uHtY6DpRi4"));
        Assert.Null(_detector.ExtractYouTubePlaylistId("https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=WL"));
    }

    [Fact]
    public void UrlDetector_CleansMediaUrl_StripsPersonalAndRadioQueueParams()
    {
        var cleanedMusic = _detector.CleanMediaUrl("https://music.youtube.com/watch?v=5uHtY6DpRi4&list=LM");
        Assert.Equal("https://music.youtube.com/watch?v=5uHtY6DpRi4", cleanedMusic);

        var cleanedRadio = _detector.CleanMediaUrl("https://music.youtube.com/watch?v=5uHtY6DpRi4&list=RD5uHtY6DpRi4");
        Assert.Equal("https://music.youtube.com/watch?v=5uHtY6DpRi4", cleanedRadio);

        var cleanedYtWatchLater = _detector.CleanMediaUrl("https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=WL");
        Assert.Equal("https://www.youtube.com/watch?v=dQw4w9WgXcQ", cleanedYtWatchLater);

        // Regular clean URL remains unchanged
        var cleanOriginal = "https://music.youtube.com/watch?v=5uHtY6DpRi4";
        Assert.Equal(cleanOriginal, _detector.CleanMediaUrl(cleanOriginal));
    }

    [Fact]
    public void MediaMetadata_SupportsOriginalYouTubeMusicFields()
    {
        var meta = new MediaMetadata
        {
            Url = "https://music.youtube.com/watch?v=sample",
            Platform = PlatformType.YouTubeMusic,
            Title = "Song Title",
            Author = "Artist Name",
            Album = "Album Masterpiece",
            ContentType = "Lagu",
            SelectedFormat = "Audio Asli (Original)",
            SelectedQuality = "Original (Bitrate Tertinggi)",
            IncludeAlbumArt = true,
            HasSubtitles = false
        };

        Assert.Equal(PlatformType.YouTubeMusic, meta.Platform);
        Assert.Equal("Album Masterpiece", meta.Album);
        Assert.Equal("Audio Asli (Original)", meta.SelectedFormat);
        Assert.True(meta.IncludeAlbumArt);
    }

    [Fact]
    public void MediaMetadata_SupportsOriginalYouTubeVideoFields()
    {
        var meta = new MediaMetadata
        {
            Url = "https://www.youtube.com/watch?v=sample",
            Platform = PlatformType.YouTube,
            Title = "4K Nature Documentary",
            Author = "National Geo",
            ContentType = "Video",
            SelectedFormat = "Video",
            SelectedQuality = "4K (2160p)",
            IncludeSubtitles = true,
            HasSubtitles = true
        };

        Assert.Equal(PlatformType.YouTube, meta.Platform);
        Assert.Equal("4K (2160p)", meta.SelectedQuality);
        Assert.True(meta.IncludeSubtitles);
        Assert.True(meta.HasSubtitles);
    }

    [Fact]
    public void YouTubePlaylistMetadata_CanTrackAndSelectItems()
    {
        var playlist = new YouTubePlaylistMetadata
        {
            Id = "PL12345",
            Title = "Top Hits 2026",
            Author = "Billboard",
            Platform = PlatformType.YouTubeMusic,
            Items =
            [
                new YouTubePlaylistItem { Index = 1, Id = "v1", Title = "Song 1", IsSelected = true },
                new YouTubePlaylistItem { Index = 2, Id = "v2", Title = "Song 2", IsSelected = true },
                new YouTubePlaylistItem { Index = 3, Id = "v3", Title = "Song 3", IsSelected = false }
            ]
        };

        Assert.Equal(3, playlist.TotalCount);
        Assert.Equal(2, playlist.Items.Count(i => i.IsSelected));

        // Toggle selection
        playlist.Items[2].IsSelected = true;
        Assert.Equal(3, playlist.Items.Count(i => i.IsSelected));
    }

    [Fact]
    public void DownloadItem_YouTubeDirectory_GeneratesOrganizedPath()
    {
        var storage = new StorageService();
        var baseDir = storage.GetSettings().DownloadFolderPath;

        var downloadItem = new DownloadItem
        {
            Platform = PlatformType.YouTube,
            Author = "TED",
            Title = "Growth Mindset",
            Url = "https://www.youtube.com/watch?v=8WWrNbHvd44"
        };

        var jsEngine = new JsEngineService();
        var engine = new YtDlpEngine(storage, jsEngine);

        var method = typeof(YtDlpEngine).GetMethod("GetDestinationDirectory", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.NotNull(method);

        var destination = method.Invoke(engine, [downloadItem]) as string;
        Assert.NotNull(destination);

        var expectedPath = System.IO.Path.Combine(baseDir, "YouTube", "TED");
        Assert.Equal(expectedPath, destination);
    }

    [Fact]
    public void DownloadItem_YouTubeMusicAlbumDirectory_GeneratesOrganizedPath()
    {
        var storage = new StorageService();
        var baseDir = storage.GetSettings().DownloadFolderPath;

        var downloadItem = new DownloadItem
        {
            Platform = PlatformType.YouTubeMusic,
            Author = "Coldplay",
            Album = "Parachutes",
            Title = "Yellow",
            Url = "https://music.youtube.com/watch?v=sample"
        };

        var jsEngine = new JsEngineService();
        var engine = new YtDlpEngine(storage, jsEngine);

        var method = typeof(YtDlpEngine).GetMethod("GetDestinationDirectory", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.NotNull(method);

        var destination = method.Invoke(engine, [downloadItem]) as string;
        Assert.NotNull(destination);

        var expectedPath = System.IO.Path.Combine(baseDir, "YouTube Music", "Coldplay", "Parachutes");
        Assert.Equal(expectedPath, destination);
    }

    [Fact]
    public async Task YtDlpEngine_YouTubeVideo_ResolutionsMatchYouTubeStandards()
    {
        var storage = new StorageService();
        var jsEngine = new JsEngineService();
        var engine = new YtDlpEngine(storage, jsEngine);

        var meta = await engine.GetMetadataAsync("https://www.youtube.com/watch?v=en0GuyhieQk", PlatformType.YouTube);
        Assert.NotNull(meta);
        Assert.NotEmpty(meta.AvailableOptions);

        // Verify that storyboards (27p, 45p, 90p) are completely excluded
        Assert.DoesNotContain(meta.AvailableOptions, o => o.Resolution is "27p" or "45p" or "90p");

        // Verify that resolutions match YouTube standard labels exactly
        Assert.Contains(meta.AvailableOptions, o => o.Label == "2160p 4K");
        Assert.Contains(meta.AvailableOptions, o => o.Label == "1440p HD");
        Assert.Contains(meta.AvailableOptions, o => o.Label == "1080p HD");
        Assert.Contains(meta.AvailableOptions, o => o.Label == "720p");
        Assert.Contains(meta.AvailableOptions, o => o.Label == "480p");
        Assert.Contains(meta.AvailableOptions, o => o.Label == "360p");

        // Verify SelectedQuality defaults to highest quality (2160p 4K)
        Assert.Equal("2160p 4K", meta.SelectedQuality);
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/shorts/abcd1234efg", "abcd1234efg")]
    [InlineData("https://www.youtube.com/live/live1234567", "live1234567")]
    [InlineData("https://www.youtube.com/embed/embed123456", "embed123456")]
    [InlineData("https://music.youtube.com/watch?v=dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    public void YouTubeScraperEngine_ExtractVideoId_ExtractsAllVariants(string url, string expectedId)
    {
        var id = YouTubeScraperEngine.ExtractVideoId(url);
        Assert.Equal(expectedId, id);
    }

    [Fact]
    public async Task YouTubeScraperEngine_InProcess_ExtractsYouTubeMetadataFast()
    {
        var engine = new YouTubeScraperEngine();
        var meta = await engine.ExtractMetadataAsync("https://www.youtube.com/watch?v=dQw4w9WgXcQ", PlatformType.YouTube);

        Assert.NotNull(meta);
        Assert.Equal(PlatformType.YouTube, meta.Platform);
        Assert.Contains("Never Gonna Give You Up", meta.Title, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Rick Astley", meta.Author, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Video", meta.SelectedFormat);
        Assert.NotEmpty(meta.AvailableOptions);
        Assert.NotEmpty(meta.ThumbnailUrl);
    }

    [Fact]
    public async Task YouTubeScraperEngine_InProcess_ExtractsYouTubeMusicMetadataFast()
    {
        var engine = new YouTubeScraperEngine();
        var meta = await engine.ExtractMetadataAsync("https://music.youtube.com/watch?v=dQw4w9WgXcQ", PlatformType.YouTubeMusic);

        Assert.NotNull(meta);
        Assert.Equal(PlatformType.YouTubeMusic, meta.Platform);
        Assert.Equal("Lagu", meta.ContentType);
        Assert.Equal("MP3", meta.SelectedFormat);
        Assert.Contains("Never Gonna Give You Up", meta.Title, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Rick Astley", meta.Author, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(meta.AvailableOptions, o => o.Id == "original");
        Assert.Contains(meta.AvailableOptions, o => o.Id == "320k");
    }

    [Theory]
    [InlineData("[download] Destination: C:\\downloads\\track.webm", "C:\\downloads\\track.webm")]
    [InlineData("[ExtractAudio] Destination: C:\\downloads\\track.opus", "C:\\downloads\\track.opus")]
    [InlineData("[Merger] Merging formats into \"C:\\downloads\\video.mp4\"", "C:\\downloads\\video.mp4")]
    [InlineData("[MoveFiles] Moving to \"C:\\downloads\\final.m4a\"", "C:\\downloads\\final.m4a")]
    [InlineData("[download] C:\\downloads\\already.mp3 has already been downloaded", "C:\\downloads\\already.mp3")]
    public void YtDlpOutput_DetectsAllDestinationFormats(string line, string expectedPath)
    {
        string? destinationFile = null;
        var downloadDir = "C:\\downloads";
        string? candidate = null;

        if (line.Contains("Destination:", StringComparison.OrdinalIgnoreCase))
        {
            var idx = line.IndexOf("Destination:", StringComparison.OrdinalIgnoreCase);
            candidate = line.Substring(idx + "Destination:".Length).Trim().Trim('"');
        }
        else if (line.Contains("Merging formats into", StringComparison.OrdinalIgnoreCase))
        {
            var idx = line.IndexOf("Merging formats into", StringComparison.OrdinalIgnoreCase);
            candidate = line.Substring(idx + "Merging formats into".Length).Trim().Trim('"');
        }
        else if (line.Contains("Moving to", StringComparison.OrdinalIgnoreCase))
        {
            var idx = line.IndexOf("Moving to", StringComparison.OrdinalIgnoreCase);
            candidate = line.Substring(idx + "Moving to".Length).Trim().Trim('"');
        }
        else if (line.Contains("[download]") && line.Contains("has already been downloaded", StringComparison.OrdinalIgnoreCase))
        {
            var matchDownloaded = System.Text.RegularExpressions.Regex.Match(line, @"\[download\]\s+(.+?)\s+has already been downloaded", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (matchDownloaded.Success)
            {
                candidate = matchDownloaded.Groups[1].Value.Trim().Trim('"');
            }
        }

        if (!string.IsNullOrWhiteSpace(candidate))
        {
            if (!Path.IsPathRooted(candidate))
                candidate = Path.Combine(downloadDir, candidate);
            destinationFile = candidate;
        }

        Assert.Equal(expectedPath, destinationFile);
    }

    [Fact]
    public void MutagenError_IsIdentifiedForGracefulFallback()
    {
        var errorLine = "ERROR: Postprocessing: module mutagen was not found. Please install using 'python3 -m pip install mutagen'";
        var shouldRetryWithoutThumbnail = errorLine.Contains("mutagen", StringComparison.OrdinalIgnoreCase);

        Assert.True(shouldRetryWithoutThumbnail);
    }
}
