using System;
using System.Collections.Generic;
using Jellyfin.LiveTv.Guide;
using Xunit;

namespace Jellyfin.LiveTv.Tests;

public class GuideManagerTests
{
    [Theory]
    [InlineData("TVHclient", true)]
    [InlineData(null, true)]
    [InlineData("Emby", false)]
    public void BelongsToFailedService_OnlyTheFailingServiceIsKept(string? serviceName, bool kept)
    {
        var failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "tvhclient" };

        Assert.Equal(kept, GuideManager.BelongsToFailedService(serviceName, failed));
        Assert.False(GuideManager.BelongsToFailedService(serviceName, []));
    }
}
