namespace Jellyfin.Api.Models.CustomizationDtos;

/// <summary>
/// An extra link in the side menu.
/// </summary>
public class CustomMenuLinkDto
{
    /// <summary>
    /// Gets or sets the text of the link.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the web address.
    /// </summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the name of a Material icon.
    /// </summary>
    public string Icon { get; set; } = "link";
}
