namespace Jellyfin.Api.Models.SeerrDtos;

/// <summary>
/// A movie or series found in Seerr.
/// </summary>
public class SeerrResultDto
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
    /// Gets or sets the title.
    /// </summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the year of release, when known.
    /// </summary>
    public string? Year { get; set; }

    /// <summary>
    /// Gets or sets the short description.
    /// </summary>
    public string? Overview { get; set; }

    /// <summary>
    /// Gets or sets the poster path on TMDb, when there is one.
    /// </summary>
    public string? PosterPath { get; set; }

    /// <summary>
    /// Gets or sets where the title stands: None, Requested, Partial or Available.
    /// </summary>
    public string Status { get; set; } = "None";
}
