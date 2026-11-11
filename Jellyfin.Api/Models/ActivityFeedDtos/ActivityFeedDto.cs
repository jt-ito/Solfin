using System;

namespace Jellyfin.Api.Models.ActivityFeedDtos;

/// <summary>
/// The household activity feed as one user sees it.
/// </summary>
public class ActivityFeedDto
{
    /// <summary>
    /// Gets or sets a value indicating whether the administrator has switched the feed on.
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether what this user watches is shown to the others.
    /// </summary>
    public bool Sharing { get; set; }

    /// <summary>
    /// Gets or sets the entries, newest first.
    /// </summary>
    public ActivityEntryDto[] Entries { get; set; } = Array.Empty<ActivityEntryDto>();
}
