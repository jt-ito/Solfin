using System;
using System.Linq;
using Jellyfin.Api.Helpers;
using Jellyfin.Api.Models.ActivityFeedDtos;
using Xunit;

namespace Jellyfin.Api.Tests.Helpers;

public class ActivityFeedHelperTests
{
    private static readonly Guid _anna = Guid.NewGuid();
    private static readonly Guid _ben = Guid.NewGuid();
    private static readonly Guid _movie = Guid.NewGuid();

    private static ActivityEntryDto Entry(Guid user, Guid item, int minutesAgo)
        => new() { UserId = user, ItemId = item, PlayedAt = new DateTime(2026, 11, 6, 12, 0, 0, DateTimeKind.Utc).AddMinutes(-minutesAgo) };

    [Fact]
    public void Merge_IsNewestFirst()
    {
        var feed = ActivityFeedHelper.Merge([Entry(_anna, Guid.NewGuid(), 30), Entry(_ben, Guid.NewGuid(), 5), Entry(_anna, Guid.NewGuid(), 10)]);

        Assert.Equal(new[] { 5, 10, 30 }, feed.Select(e => (int)(new DateTime(2026, 11, 6, 12, 0, 0, DateTimeKind.Utc) - e.PlayedAt).TotalMinutes));
    }

    [Fact]
    public void Merge_ShowsTheSameItemOncePerUser()
    {
        var feed = ActivityFeedHelper.Merge([Entry(_anna, _movie, 60), Entry(_anna, _movie, 5), Entry(_ben, _movie, 20)]);

        Assert.Equal(2, feed.Length);
        Assert.Equal(5, (int)(new DateTime(2026, 11, 6, 12, 0, 0, DateTimeKind.Utc) - feed[0].PlayedAt).TotalMinutes);
    }

    [Fact]
    public void Merge_IsCapped()
    {
        var feed = ActivityFeedHelper.Merge(Enumerable.Range(0, 200).Select(i => Entry(_anna, Guid.NewGuid(), i)));

        Assert.Equal(ActivityFeedHelper.Total, feed.Length);
    }
}
