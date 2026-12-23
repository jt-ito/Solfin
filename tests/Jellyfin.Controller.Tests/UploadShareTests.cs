using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Model.Configuration;
using Xunit;

namespace Jellyfin.Controller.Tests;

public class UploadShareTests
{
    private readonly AdaptiveBitrateOptions _options = new() { Enabled = true, UploadMbps = 40 };

    [Theory]
    [InlineData("Jellyfin Android TV", "Living room", 0, 15_000_000)] // all free: the TV maximum
    [InlineData("Jellyfin Android TV", "Living room", 24_000_000, 10_000_000)] // 34 shareable, 24 used
    [InlineData("Jellyfin Android TV", "Living room", 90_000_000, 4_000_000)] // full: the TV minimum
    [InlineData("Jellyfin Android", "Pixel", 0, 5_000_000)]
    [InlineData("Jellyfin iOS", "iPad", 0, 8_000_000)]
    [InlineData("Jellyfin Web", "Chrome", 90_000_000, 2_000_000)]
    public void Limit_GivesWhatIsFree_WithinTheDeviceBounds(string client, string device, long used, int expected)
        => Assert.Equal(expected, UploadShare.Limit(_options, client, device, used));

    [Fact]
    public void Limit_DoesNothing_UnlessSwitchedOnWithAnUploadSpeed()
    {
        Assert.Null(UploadShare.Limit(new AdaptiveBitrateOptions { UploadMbps = 40 }, "Jellyfin Web", "Chrome", 0));
        Assert.Null(UploadShare.Limit(new AdaptiveBitrateOptions { Enabled = true }, "Jellyfin Web", "Chrome", 0));
    }
}
