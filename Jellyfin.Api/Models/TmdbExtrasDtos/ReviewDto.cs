namespace Jellyfin.Api.Models.TmdbExtrasDtos;

/// <summary>
/// A review of a title from TMDb.
/// </summary>
public class ReviewDto
{
    /// <summary>
    /// Gets or sets who wrote it.
    /// </summary>
    public string Author { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the rating out of 10, or null if they gave none.
    /// </summary>
    public double? Rating { get; set; }

    /// <summary>
    /// Gets or sets the text, plain and shortened.
    /// </summary>
    public string Content { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets when it was written, or null.
    /// </summary>
    public string? Date { get; set; }

    /// <summary>
    /// Gets or sets the address of the review on TMDb, or null.
    /// </summary>
    public string? Url { get; set; }
}
