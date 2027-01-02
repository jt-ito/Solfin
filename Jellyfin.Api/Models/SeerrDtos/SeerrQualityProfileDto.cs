namespace Jellyfin.Api.Models.SeerrDtos;

/// <summary>
/// A quality profile on a Radarr or Sonarr server in Seerr.
/// </summary>
public class SeerrQualityProfileDto
{
    /// <summary>
    /// Gets or sets the profile id.
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// Gets or sets the profile name.
    /// </summary>
    public string Name { get; set; } = string.Empty;
}
