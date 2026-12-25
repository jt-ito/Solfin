using System;
using Jellyfin.Api.Helpers;
using Xunit;

namespace Jellyfin.Api.Tests.Helpers;

public class ShareLinkSignerTests
{
    [Fact]
    public void IsValid_OnlyForTheSignedItemUserAndTime()
    {
        var item = Guid.NewGuid();
        var user = Guid.NewGuid();
        var later = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds();
        var signature = ShareLinkSigner.Sign(item, user, later);

        Assert.True(ShareLinkSigner.IsValid(item, user, later, signature));
        Assert.False(ShareLinkSigner.IsValid(Guid.NewGuid(), user, later, signature));
        Assert.False(ShareLinkSigner.IsValid(item, Guid.NewGuid(), later, signature));
        Assert.False(ShareLinkSigner.IsValid(item, user, later + 1, signature));
        Assert.False(ShareLinkSigner.IsValid(item, user, later, "00"));
        Assert.False(ShareLinkSigner.IsValid(item, user, 1, ShareLinkSigner.Sign(item, user, 1)));
    }
}
