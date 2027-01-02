namespace Jellyfin.Api.Models.SeerrDtos;

/// <summary>
/// A cast member for a movie or series from Seerr.
/// </summary>
public class SeerrCastDto
{
    /// <summary>
    /// Gets or sets the actor's name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the character played.
    /// </summary>
    public string? Character { get; set; }

    /// <summary>
    /// Gets or sets the TMDb profile image path.
    /// </summary>
    public string? ProfilePath { get; set; }
}
