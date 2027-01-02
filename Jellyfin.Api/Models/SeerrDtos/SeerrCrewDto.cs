namespace Jellyfin.Api.Models.SeerrDtos;

/// <summary>
/// A crew member for a movie or series from Seerr.
/// </summary>
public class SeerrCrewDto
{
    /// <summary>
    /// Gets or sets the person's name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the crew job (e.g. Director, Writer).
    /// </summary>
    public string Job { get; set; } = string.Empty;
}
