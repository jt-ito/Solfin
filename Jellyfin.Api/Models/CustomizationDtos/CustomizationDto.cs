using System.Collections.Generic;

namespace Jellyfin.Api.Models.CustomizationDtos;

/// <summary>
/// What an administrator has customized for everyone.
/// </summary>
public class CustomizationDto
{
    /// <summary>
    /// Gets or sets the extra side menu links.
    /// </summary>
    public IReadOnlyList<CustomMenuLinkDto> MenuLinks { get; set; } = [];

    /// <summary>
    /// Gets or sets a value indicating whether a paused video shows the title and synopsis.
    /// </summary>
    public bool PauseScreenEnabled { get; set; }

    /// <summary>
    /// Gets or sets which Solfin features are switched on, by name.
    /// </summary>
    public IReadOnlyDictionary<string, bool> Features { get; set; } = new Dictionary<string, bool>();

    /// <summary>
    /// Gets or sets how the skip button behaves.
    /// </summary>
    public SkipButtonDto SkipButton { get; set; } = new();
}
