using System.Text.Json;
using Jellyfin.Extensions.Json;
using MediaBrowser.Model.Dto;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Dto;

public class TrickplayInfoDtoTests
{
    [Fact]
    public void Json_RoundTrips()
    {
        var info = new TrickplayInfoDto { Width = 320, Height = 180, Interval = 10000 };

        Assert.Equal(info, JsonSerializer.Deserialize<TrickplayInfoDto>(JsonSerializer.Serialize(info, JsonDefaults.Options), JsonDefaults.Options));
    }
}
