using NesiaDownloader.Services;
using Xunit;

namespace NesiaDownloader.Tests;

[Collection("TikTokAccountShieldSequential")]
public sealed class TikTokAccountShieldTests : IDisposable
{
    public TikTokAccountShieldTests()
    {
        TikTokAccountShield.ResetCoolDown();
        TikTokAccountShield.BypassDelayForTesting = true;
    }

    public void Dispose()
    {
        TikTokAccountShield.ResetCoolDown();
    }

    [Fact]
    public void ResetCoolDown_ClearsCooldownState()
    {
        TikTokAccountShield.TripCircuitBreaker("Test rate limit", hours: 1);
        Assert.True(TikTokAccountShield.IsUnderCoolDown());
        Assert.True(TikTokAccountShield.GetRemainingCoolDownMinutes() > 0);
        Assert.Equal("Test rate limit", TikTokAccountShield.GetLastCoolDownReason());

        TikTokAccountShield.ResetCoolDown();
        Assert.False(TikTokAccountShield.IsUnderCoolDown());
        Assert.Equal(0, TikTokAccountShield.GetRemainingCoolDownMinutes());
        Assert.Null(TikTokAccountShield.GetLastCoolDownReason());
    }

    [Fact]
    public void InspectResponse_TripsOnThreeConsecutive429()
    {
        TikTokAccountShield.InspectResponse(429, "Too Many Requests");
        Assert.False(TikTokAccountShield.IsUnderCoolDown());

        TikTokAccountShield.InspectResponse(429, "Too Many Requests");
        Assert.False(TikTokAccountShield.IsUnderCoolDown());

        Assert.Throws<InvalidOperationException>(() =>
            TikTokAccountShield.InspectResponse(429, "Too Many Requests"));
        Assert.True(TikTokAccountShield.IsUnderCoolDown());
    }

    [Fact]
    public void InspectResponse_Resets429CounterOnSuccess()
    {
        TikTokAccountShield.InspectResponse(429, "Too Many Requests");
        TikTokAccountShield.InspectResponse(429, "Too Many Requests");
        TikTokAccountShield.InspectResponse(200, "{\"statusCode\":0}");
        TikTokAccountShield.InspectResponse(429, "Too Many Requests");

        Assert.False(TikTokAccountShield.IsUnderCoolDown());
    }

    [Theory]
    [InlineData("{\"statusCode\":10000,\"statusMsg\":\"verify\"}")]
    [InlineData("{\"status_code\":10000,\"verify_check\":\"captcha\"}")]
    [InlineData("{\"statusCode\":2483,\"statusMsg\":\"risk\"}")]
    [InlineData("{\"status_code\":10202,\"statusMsg\":\"restricted\"}")]
    [InlineData("<html><body><div class=\"tiktok-verify-page\"></div></body></html>")]
    public void InspectResponse_TripsImmediatelyOnCaptchaOrRestriction(string payload)
    {
        string? alertedReason = null;
        Action<string> handler = reason => alertedReason = reason;
        TikTokAccountShield.OnSecurityAlertTriggered += handler;
        try
        {
            Assert.Throws<InvalidOperationException>(() =>
                TikTokAccountShield.InspectResponse(200, payload));
            Assert.True(TikTokAccountShield.IsUnderCoolDown());
            Assert.False(string.IsNullOrWhiteSpace(alertedReason));
        }
        finally
        {
            TikTokAccountShield.OnSecurityAlertTriggered -= handler;
        }
    }
}
