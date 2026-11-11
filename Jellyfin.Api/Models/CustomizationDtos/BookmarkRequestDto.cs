namespace Jellyfin.Api.Models.CustomizationDtos;

/// <summary>
/// A place in a video to bookmark.
/// </summary>
public class BookmarkRequestDto
{
    /// <summary>
    /// Gets or sets the position in seconds from the start.
    /// </summary>
    public int Seconds { get; set; }

    /// <summary>
    /// Gets or sets an optional label. Bookmarking the same position again changes its label.
    /// </summary>
    public string? Label { get; set; }
}
