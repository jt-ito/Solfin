using System.Collections.Generic;
using System.Linq;
using Jellyfin.Api.Models.ActivityFeedDtos;

namespace Jellyfin.Api.Helpers;

/// <summary>
/// Puts what the users watched into one list.
/// </summary>
public static class ActivityFeedHelper
{
    /// <summary>
    /// The most entries one user adds to the feed.
    /// </summary>
    public const int PerUser = 15;

    /// <summary>
    /// The most entries the feed has.
    /// </summary>
    public const int Total = 50;

    /// <summary>
    /// Newest first, and when a user watched the same item more than once only the latest counts.
    /// </summary>
    /// <param name="entries">Entries of all users.</param>
    /// <returns>The feed.</returns>
    public static ActivityEntryDto[] Merge(IEnumerable<ActivityEntryDto> entries)
        => entries
            .OrderByDescending(e => e.PlayedAt)
            .DistinctBy(e => (e.UserId, e.ItemId))
            .Take(Total)
            .ToArray();
}
