using System.Collections.Generic;

namespace Jellyfin.Api.Models.ArrDtos;

/// <summary>
/// What Sonarr and Radarr are downloading and waiting for.
/// </summary>
public class ArrOverviewDto
{
    /// <summary>
    /// Gets or sets a value indicating whether the feature is switched on and has an address and key.
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Gets or sets the names of the services that could not be reached.
    /// </summary>
    public IReadOnlyList<string> Unreachable { get; set; } = [];

    /// <summary>
    /// Gets or sets the downloads.
    /// </summary>
    public IReadOnlyList<ArrQueueItemDto> Queue { get; set; } = [];

    /// <summary>
    /// Gets or sets what is coming in the next two weeks.
    /// </summary>
    public IReadOnlyList<ArrUpcomingDto> Upcoming { get; set; } = [];
}
