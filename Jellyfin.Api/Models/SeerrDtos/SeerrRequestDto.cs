namespace Jellyfin.Api.Models.SeerrDtos;

/// <summary>
/// What to request.
/// </summary>
public class SeerrRequestDto
{
    /// <summary>
    /// Gets or sets the kind, movie or tv.
    /// </summary>
    public string MediaType { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the TMDb id.
    /// </summary>
    public int TmdbId { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether to request the 4K version.
    /// </summary>
    public bool Is4k { get; set; }

    /// <summary>
    /// Gets or sets the optional destination server id.
    /// </summary>
    public int? ServerId { get; set; }

    /// <summary>
    /// Gets or sets the optional quality profile id.
    /// </summary>
    public int? ProfileId { get; set; }

    /// <summary>
    /// Gets or sets the optional root folder path.
    /// </summary>
    public string? RootFolder { get; set; }
}
