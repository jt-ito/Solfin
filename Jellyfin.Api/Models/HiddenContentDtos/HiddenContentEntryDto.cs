using System;

namespace Jellyfin.Api.Models.HiddenContentDtos;

/// <summary>
/// An item a user has hidden from lists.
/// </summary>
public class HiddenContentEntryDto
{
    /// <summary>
    /// Gets or sets the id of the hidden item.
    /// </summary>
    public Guid ItemId { get; set; }

    /// <summary>
    /// Gets or sets the name of the item.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the type of the item, for example Movie, Series, Season or Episode.
    /// </summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the id of the show the item belongs to, if it is a season or an episode.
    /// </summary>
    public Guid? SeriesId { get; set; }

    /// <summary>
    /// Gets or sets the name of the show the item belongs to, if it is a season or an episode.
    /// </summary>
    public string? SeriesName { get; set; }

    /// <summary>
    /// Gets or sets the season number, if the item is a season or an episode.
    /// </summary>
    public int? SeasonNumber { get; set; }

    /// <summary>
    /// Gets or sets the episode number, if the item is an episode.
    /// </summary>
    public int? EpisodeNumber { get; set; }
}
