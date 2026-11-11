namespace Jellyfin.Api.Models.ArrDtos;

/// <summary>
/// Something Sonarr or Radarr is downloading.
/// </summary>
public class ArrQueueItemDto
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
    /// Gets or sets how the download stands, as the service words it.
    /// </summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets how much is downloaded, 0 to 100.
    /// </summary>
    public int Progress { get; set; }

    /// <summary>
    /// Gets or sets the time left as the service words it, or null.
    /// </summary>
    public string? TimeLeft { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the service reports a warning or error.
    /// </summary>
    public bool Problem { get; set; }
}
