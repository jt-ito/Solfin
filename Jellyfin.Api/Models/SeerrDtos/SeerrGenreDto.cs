namespace Jellyfin.Api.Models.SeerrDtos;

/// <summary>
/// A TMDb/Seerr genre entry.
/// </summary>
public class SeerrGenreDto
{
    /// <summary>
    /// Gets or sets the genre id.
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// Gets or sets the genre name.
    /// </summary>
    public string Name { get; set; } = string.Empty;
}
