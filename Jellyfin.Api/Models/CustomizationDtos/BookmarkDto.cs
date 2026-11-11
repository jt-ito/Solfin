using System;

namespace Jellyfin.Api.Models.CustomizationDtos;

/// <summary>
/// A bookmarked place in a video.
/// </summary>
public class BookmarkDto
{
    /// <summary>
    /// Gets or sets the position in seconds from the start.
    /// </summary>
    public int Seconds { get; set; }

    /// <summary>
    /// Gets or sets the label the user gave it, or null.
    /// </summary>
    public string? Label { get; set; }

    /// <summary>
    /// Gets or sets the item, filled in when listing all bookmarks.
    /// </summary>
    public Guid? ItemId { get; set; }

    /// <summary>
    /// Gets or sets the name of the item, filled in when listing all bookmarks.
    /// </summary>
    public string? ItemName { get; set; }

    /// <summary>
    /// Gets or sets the name of the series, for episodes, filled in when listing all bookmarks.
    /// </summary>
    public string? SeriesName { get; set; }

    /// <summary>
    /// Gets or sets the type of the item, filled in when listing all bookmarks.
    /// </summary>
    public string? ItemType { get; set; }
}
