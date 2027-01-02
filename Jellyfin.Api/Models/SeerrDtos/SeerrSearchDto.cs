namespace Jellyfin.Api.Models.SeerrDtos;

/// <summary>
/// The result of searching Seerr.
/// </summary>
public class SeerrSearchDto
{
    /// <summary>
    /// Gets or sets a value indicating whether Seerr is switched on and set up.
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Gets or sets the titles found.
    /// </summary>
    public SeerrResultDto[] Results { get; set; } = [];
}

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
