using NesiaDownloader.Models;
using NesiaDownloader.Services;
using Xunit;

namespace NesiaDownloader.Tests;

public class UrlDetectorServiceTests
{
    private readonly UrlDetectorService _detector = new();

    [Theory]
    [InlineData("https://www.instagram.com/p/C3123456789/", PlatformType.Instagram)]
    [InlineData("https://www.instagram.com/p/DeOAiC5FI2f/?utm_source=ig_web_copy_link&stkn=NTc4MTIwNjQ2YQ==", PlatformType.Instagram)]
    [InlineData("https://instagram.com/reel/C8abcde123/", PlatformType.Instagram)]
    [InlineData("https://instagr.am/tv/C99999/", PlatformType.Instagram)]
    [InlineData("https://www.tiktok.com/@creator/video/1234567890123456", PlatformType.TikTok)]
    [InlineData("https://vt.tiktok.com/ZS8yB1234/", PlatformType.TikTok)]
    [InlineData("https://vm.tiktok.com/ZM8123456/", PlatformType.TikTok)]
    [InlineData("https://x.com/user/status/123456789", PlatformType.X)]
    [InlineData("https://x.com/i/status/123456789", PlatformType.X)]
    [InlineData("https://twitter.com/user/status/123456789", PlatformType.X)]
    [InlineData("https://mobile.twitter.com/user/status/123456789", PlatformType.X)]
    [InlineData("https://mobile.x.com/user/status/123456789", PlatformType.X)]
    [InlineData("https://fixupx.com/user/status/123456789", PlatformType.X)]
    [InlineData("https://vxtwitter.com/user/status/123456789", PlatformType.X)]
    [InlineData("https://fxtwitter.com/user/status/123456789", PlatformType.X)]
    [InlineData("https://pbs.twimg.com/media/abcXYZ123?format=jpg", PlatformType.X)]
    [InlineData("https://t.co/abcXYZ123", PlatformType.X)]
    [InlineData("https://music.youtube.com/watch?v=dQw4w9WgXcQ", PlatformType.YouTubeMusic)]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", PlatformType.YouTube)]
    [InlineData("https://youtu.be/dQw4w9WgXcQ", PlatformType.YouTube)]
    [InlineData("https://youtube.com/shorts/abcdef12345", PlatformType.YouTube)]
    [InlineData("https://facebook.com/watch/?v=123", PlatformType.Unknown)]
    [InlineData("https://github.com", PlatformType.Unknown)]
    [InlineData("", PlatformType.Unknown)]
    [InlineData("   ", PlatformType.Unknown)]
    public void DetectPlatform_RecognizesUrlsCorrectly(string url, PlatformType expected)
    {
        var result = _detector.DetectPlatform(url);
        Assert.Equal(expected, result);
    }

    [Fact]
    public void YouTubeMusic_HasPrecedenceOverGeneralYouTube()
    {
        var url = "https://music.youtube.com/watch?v=abc12345";
        var result = _detector.DetectPlatform(url);
        Assert.Equal(PlatformType.YouTubeMusic, result);
    }

    [Fact]
    public void GetPlatformName_ReturnsDesignMdNames()
    {
        Assert.Equal("Instagram", _detector.GetPlatformName(PlatformType.Instagram));
        Assert.Equal("TikTok", _detector.GetPlatformName(PlatformType.TikTok));
        Assert.Equal("X (Twitter)", _detector.GetPlatformName(PlatformType.X));
        Assert.Equal("YouTube Music", _detector.GetPlatformName(PlatformType.YouTubeMusic));
        Assert.Equal("YouTube", _detector.GetPlatformName(PlatformType.YouTube));
    }

    [Theory]
    [InlineData("https://www.instagram.com/kiadawiyaa/", true)]
    [InlineData("https://instagram.com/kiadawiyaa", true)]
    [InlineData("https://www.instagram.com/kiadawiyaa/?utm_source=ig_web_copy_link", true)]
    [InlineData("https://www.instagram.com/share/p/DeOAiC5FI2f/", false)]
    [InlineData("https://www.instagram.com/share/reel/C8abcde123/", false)]
    [InlineData("https://www.instagram.com/share/C8abcde123/", false)]
    [InlineData("https://www.instagram.com/p/DeOAiC5FI2f/", false)]
    [InlineData("https://www.instagram.com/reel/C8abcde123/", false)]
    [InlineData("https://www.instagram.com/stories/highlights/12345/", false)]
    [InlineData("https://www.instagram.com/stories/kiadawiyaa/3456789/", false)]
    [InlineData("https://www.instagram.com/explore/", false)]
    [InlineData("https://tiktok.com/@user", false)]
    public void IsInstagramProfileUrl_DetectsProfileCorrectly(string url, bool expected)
    {
        var result = _detector.IsInstagramProfileUrl(url);
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("https://www.instagram.com/share/p/DeOAiC5FI2f/", "DeOAiC5FI2f")]
    [InlineData("https://www.instagram.com/share/reel/C8abcde123/", "C8abcde123")]
    [InlineData("https://www.instagram.com/share/XyZ999/", "XyZ999")]
    [InlineData("https://www.instagram.com/p/DeOAiC5FI2f/?igsh=123", "DeOAiC5FI2f")]
    [InlineData("https://ddinstagram.com/reel/C8abcde123/", "C8abcde123")]
    [InlineData("https://www.instagram.com/stories/highlights/1802348234/", "1802348234")]
    [InlineData("https://www.instagram.com/stories/kiadawiyaa/34567890123/", "34567890123")]
    public void ExtractInstagramShortcode_ExtractsAccurately(string url, string expectedShortcode)
    {
        var result = _detector.ExtractInstagramShortcode(url);
        Assert.Equal(expectedShortcode, result);
    }

    [Theory]
    [InlineData("https://www.instagram.com/stories/kiadawiyaa/34567890123/", true)]
    [InlineData("https://www.instagram.com/stories/highlights/1802348234/", true)]
    [InlineData("https://ddinstagram.com/stories/user/123/", true)]
    [InlineData("https://www.instagram.com/p/DeOAiC5FI2f/", false)]
    [InlineData("https://www.instagram.com/kiadawiyaa/", false)]
    public void IsInstagramStoryUrl_IdentifiesStoriesCorrectly(string url, bool expected)
    {
        var result = _detector.IsInstagramStoryUrl(url);
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("https://www.instagram.com/p/DeOAiC5FI2f/?utm_source=ig_web_copy_link&igsh=NTc4", "https://www.instagram.com/p/DeOAiC5FI2f/")]
    [InlineData("https://www.instagram.com/share/p/DeOAiC5FI2f/", "https://www.instagram.com/p/DeOAiC5FI2f/")]
    [InlineData("https://www.instagram.com/share/reel/C8abcde123/", "https://www.instagram.com/reel/C8abcde123/")]
    [InlineData("https://ddinstagram.com/p/DeOAiC5FI2f/", "https://www.instagram.com/p/DeOAiC5FI2f/")]
    [InlineData("https://www.instagram.com/kiadawiyaa/?utm_source=ig_web_copy_link", "https://www.instagram.com/kiadawiyaa/")]
    [InlineData("https://www.instagram.com/p/DePP0X7mitL/?utm_source=ig_web_copy_link&exln=MzRlODBiNWFlZA==&srtk=MzRlODBiNWFlZA==", "https://www.instagram.com/p/DePP0X7mitL/")]
    [InlineData("https://www.instagram.com/p/DePP0X7mitL/?img_index=1", "https://www.instagram.com/p/DePP0X7mitL/?img_index=1")]
    [InlineData("https://www.instagram.com/p/DePP0X7mitL/?utm_source=ig_web_copy_link&exln=MzRlODBiNWFlZA==&srtk=MzRlODBiNWFlZA==&img_index=1", "https://www.instagram.com/p/DePP0X7mitL/?img_index=1")]
    public void CleanMediaUrl_CleansInstagramTrackingParameters(string url, string expected)
    {
        var result = _detector.CleanMediaUrl(url);
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("https://www.instagram.com/p/DePP0X7mitL/?img_index=1", 1)]
    [InlineData("https://www.instagram.com/p/DePP0X7mitL/?utm_source=ig_web_copy_link&img_index=8", 8)]
    [InlineData("https://www.instagram.com/p/DePP0X7mitL/", null)]
    [InlineData("https://www.instagram.com/p/DePP0X7mitL/?img_index=0", null)]
    public void ExtractInstagramImageIndex_ExtractsValidIndices(string url, int? expected)
    {
        var result = _detector.ExtractInstagramImageIndex(url);
        Assert.Equal(expected, result);
    }

    [Fact]
    public void DetectPlatform_SupportsPreferredPlatformForUsernameInput()
    {
        // When in Instagram tab, @username should be recognized as Instagram
        var igResult = _detector.DetectPlatform("@kiadawiyaa", PlatformType.Instagram);
        Assert.Equal(PlatformType.Instagram, igResult);

        // By default without preferred platform, @username defaults to TikTok
        var defaultResult = _detector.DetectPlatform("@kiadawiyaa");
        Assert.Equal(PlatformType.TikTok, defaultResult);
    }

    [Theory]
    [InlineData("https://www.tiktok.com/@khaby.lame", true)]
    [InlineData("https://www.tiktok.com/@khaby.lame/", true)]
    [InlineData("https://www.tiktok.com/@khaby.lame?_r=1&_t=8aBC", true)]
    [InlineData("@khaby.lame", true)]
    [InlineData("https://www.tiktok.com/@khaby.lame/video/7106594312292453678", false)]
    [InlineData("https://www.tiktok.com/@khaby.lame/photo/7106594312292453678", false)]
    [InlineData("https://www.tiktok.com/@khaby.lame/story/7106594312292453678", false)]
    [InlineData("https://vt.tiktok.com/ZS8yB1234/", false)]
    [InlineData("https://vm.tiktok.com/ZM8123456/", false)]
    [InlineData("https://www.tiktok.com/explore", false)]
    [InlineData("https://www.tiktok.com/foryou", false)]
    public void IsTikTokProfileUrl_DetectsProfileCorrectly(string url, bool expected)
    {
        var result = _detector.IsTikTokProfileUrl(url);
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("https://www.tiktok.com/@khaby.lame/story/7106594312292453678", true)]
    [InlineData("https://www.tiktok.com/@khaby.lame/story/7106594312292453678?_r=1", true)]
    [InlineData("https://www.tiktok.com/@khaby.lame/video/7106594312292453678", false)]
    [InlineData("https://www.tiktok.com/@khaby.lame/photo/7106594312292453678", false)]
    [InlineData("https://www.tiktok.com/@khaby.lame", false)]
    public void IsTikTokStoryUrl_DetectsStoriesCorrectly(string url, bool expected)
    {
        var result = _detector.IsTikTokStoryUrl(url);
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("https://www.tiktok.com/@khaby.lame", "khaby.lame")]
    [InlineData("https://www.tiktok.com/@khaby.lame?_r=1", "khaby.lame")]
    [InlineData("@khaby.lame", "khaby.lame")]
    [InlineData("https://www.tiktok.com/@tiktok/video/123", "tiktok")]
    public void ExtractTikTokUsername_ExtractsAccurately(string url, string expected)
    {
        var result = _detector.ExtractTikTokUsername(url);
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("https://www.tiktok.com/@khaby.lame/video/7106594312292453678", "7106594312292453678")]
    [InlineData("https://www.tiktok.com/@khaby.lame/photo/7106594312292453678?_r=1", "7106594312292453678")]
    [InlineData("https://www.tiktok.com/@khaby.lame/story/7106594312292453678", "7106594312292453678")]
    [InlineData("https://www.tiktok.com/@khaby.lame", null)]
    public void ExtractTikTokId_ExtractsAccurately(string url, string? expected)
    {
        var result = _detector.ExtractTikTokId(url);
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("https://www.tiktok.com/@creator/video/7106594312292453678?is_from_webapp=1&sender_device=pc", "https://www.tiktok.com/@creator/video/7106594312292453678")]
    [InlineData("https://www.tiktok.com/@creator/photo/7106594312292453678?_r=1&_t=8aBC", "https://www.tiktok.com/@creator/photo/7106594312292453678")]
    [InlineData("https://www.tiktok.com/@creator/story/7106594312292453678?_r=1", "https://www.tiktok.com/@creator/story/7106594312292453678")]
    [InlineData("https://vt.tiktok.com/ZS8yB1234/?k=1&utm_source=copy", "https://vt.tiktok.com/ZS8yB1234/")]
    [InlineData("https://vm.tiktok.com/ZM8123456/?k=1", "https://vm.tiktok.com/ZM8123456/")]
    [InlineData("https://www.tiktok.com/t/ZT8yB1234/?k=1", "https://www.tiktok.com/t/ZT8yB1234/")]
    [InlineData("https://www.tiktok.com/@khaby.lame?_r=1&_t=8aBC", "https://www.tiktok.com/@khaby.lame/")]
    public void CleanMediaUrl_CleansTikTokTrackingParameters(string url, string expected)
    {
        var result = _detector.CleanMediaUrl(url);
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("https://x.com/elonmusk/status/1888999999999999999", true)]
    [InlineData("https://twitter.com/elonmusk/status/1888999999999999999?s=20", true)]
    [InlineData("https://fixupx.com/elonmusk/status/1888999999999999999", true)]
    [InlineData("https://vxtwitter.com/elonmusk/status/1888999999999999999", true)]
    [InlineData("https://fxtwitter.com/elonmusk/status/1888999999999999999", true)]
    [InlineData("https://x.com/i/status/1888999999999999999", true)]
    [InlineData("1888999999999999999", true)]
    [InlineData("https://x.com/elonmusk", false)]
    [InlineData("https://twitter.com/home", false)]
    public void IsXStatusUrl_DetectsStatusCorrectly(string url, bool expected)
    {
        var result = _detector.IsXStatusUrl(url);
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("https://x.com/elonmusk/status/1888999999999999999", "1888999999999999999")]
    [InlineData("https://twitter.com/user/status/123456789?s=20&t=abc", "123456789")]
    [InlineData("https://fixupx.com/user/status/987654321", "987654321")]
    [InlineData("https://x.com/i/status/555555555", "555555555")]
    [InlineData("1888999999999999999", "1888999999999999999")]
    [InlineData("https://x.com/elonmusk", null)]
    public void ExtractXStatusId_ExtractsAccurately(string url, string? expected)
    {
        var result = _detector.ExtractXStatusId(url);
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("https://x.com/elonmusk/status/1888999999999999999", "elonmusk")]
    [InlineData("https://twitter.com/nasa/status/123", "nasa")]
    [InlineData("https://fixupx.com/github/status/456", "github")]
    [InlineData("https://x.com/i/status/789", null)]
    public void ExtractXUsername_ExtractsAccurately(string url, string? expected)
    {
        var result = _detector.ExtractXUsername(url);
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("https://twitter.com/user/status/123456789?s=20&t=abcXYZ123", "https://x.com/user/status/123456789")]
    [InlineData("https://x.com/user/status/123456789?ref_src=twsrc%5Etfw", "https://x.com/user/status/123456789")]
    [InlineData("https://fixupx.com/user/status/123456789", "https://x.com/user/status/123456789")]
    [InlineData("https://vxtwitter.com/user/status/123456789", "https://x.com/user/status/123456789")]
    [InlineData("https://fxtwitter.com/user/status/123456789", "https://x.com/user/status/123456789")]
    public void CleanMediaUrl_CleansXTrackingParameters(string url, string expected)
    {
        var result = _detector.CleanMediaUrl(url);
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ&si=123&t=15s", "dQw4w9WgXcQ")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/shorts/abcd1234efg", "abcd1234efg")]
    [InlineData("https://www.youtube.com/live/live1234567", "live1234567")]
    [InlineData("https://www.youtube.com/embed/embed123456", "embed123456")]
    [InlineData("https://music.youtube.com/watch?v=dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/@handle", null)]
    public void ExtractYouTubeVideoId_ExtractsAccurately(string url, string? expected)
    {
        var result = _detector.ExtractYouTubeVideoId(url);
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("https://www.youtube.com/shorts/abcd1234efg", true)]
    [InlineData("https://youtube.com/shorts/abcd1234efg?feature=share", true)]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", false)]
    public void IsYouTubeShortsUrl_DetectsShortsCorrectly(string url, bool expected)
    {
        var result = _detector.IsYouTubeShortsUrl(url);
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("https://www.youtube.com/live/live1234567", true)]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", false)]
    public void IsYouTubeLiveUrl_DetectsLiveStreamsCorrectly(string url, bool expected)
    {
        var result = _detector.IsYouTubeLiveUrl(url);
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ&si=abc123XYZ&feature=shared&t=15s", "https://www.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://music.youtube.com/watch?v=dQw4w9WgXcQ&si=abc123XYZ&feature=shared", "https://music.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/shorts/abcd1234efg?feature=share&si=abc", "https://www.youtube.com/shorts/abcd1234efg")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ?si=abc123XYZ&feature=shared", "https://www.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/live/live1234567?feature=shared", "https://www.youtube.com/live/live1234567")]
    [InlineData("https://www.youtube.com/embed/embed123456", "https://www.youtube.com/watch?v=embed123456")]
    [InlineData("https://music.youtube.com/browse/MPREb_1234567", "https://music.youtube.com/browse/MPREb_1234567")]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=PL123456789&index=3", "https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=PL123456789")]
    public void CleanMediaUrl_CleansYouTubeTrackingParameters(string url, string expected)
    {
        var result = _detector.CleanMediaUrl(url);
        Assert.Equal(expected, result);
    }
}
