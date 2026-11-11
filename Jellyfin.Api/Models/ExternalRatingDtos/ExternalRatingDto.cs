namespace Jellyfin.Api.Models.ExternalRatingDtos;

/// <summary>
/// A rating of an item on another site.
/// </summary>
public class ExternalRatingDto
{
    /// <summary>
    /// Gets or sets the site, for example imdb, letterboxd, tomatoes or metacritic.
    /// </summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the rating as the site shows it (for example 7.5 out of 10, or 85 percent).
    /// </summary>
    public double? Value { get; set; }

    /// <summary>
    /// Gets or sets the rating on a scale of 0 to 100, so ratings of different sites can be compared.
    /// </summary>
    public double? Score { get; set; }

    /// <summary>
    /// Gets or sets how many votes the rating is based on, when known.
    /// </summary>
    public int? Votes { get; set; }
}
