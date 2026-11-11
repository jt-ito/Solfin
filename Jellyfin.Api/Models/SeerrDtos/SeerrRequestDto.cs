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
}
