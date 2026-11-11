namespace Jellyfin.Api.Models.ArrDtos;

/// <summary>
/// Where a title can be opened in Sonarr and Radarr.
/// </summary>
public class ArrLinksDto
{
    /// <summary>
    /// Gets or sets the page of the series in Sonarr, or null when Sonarr does not have it.
    /// </summary>
    public string? Sonarr { get; set; }

    /// <summary>
    /// Gets or sets the page of the movie in Radarr, or null when Radarr does not have it.
    /// </summary>
    public string? Radarr { get; set; }
}
