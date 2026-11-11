namespace Jellyfin.Api.Models.HiddenContentDtos;

/// <summary>
/// A summary of a user's hidden content.
/// </summary>
public class HiddenContentInfoDto
{
    /// <summary>
    /// Gets or sets the number of hidden items.
    /// </summary>
    public int Count { get; set; }

    /// <summary>
    /// Gets or sets the most items that can be hidden.
    /// </summary>
    public int Limit { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether a PIN protects the list.
    /// </summary>
    public bool HasPin { get; set; }
}
