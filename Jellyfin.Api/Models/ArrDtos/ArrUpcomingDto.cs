using System;

namespace Jellyfin.Api.Models.ArrDtos;

/// <summary>
/// Something Sonarr or Radarr is waiting for, not downloaded yet.
/// </summary>
public class ArrUpcomingDto
{
    /// <summary>
    /// Gets or sets the service it comes from: Sonarr or Radarr.
    /// </summary>
    public string Service { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the title, with the episode for series.
    /// </summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets when it is released or airs.
    /// </summary>
    public DateTime Date { get; set; }
}
