namespace Jellyfin.Api.Models.AutoConfigurationDtos;

/// <summary>
/// One setting that would be better for this machine.
/// </summary>
public class AutoConfigurationRecommendationDto
{
    /// <summary>
    /// Gets or sets the name that is used to apply it.
    /// </summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the setting, in words.
    /// </summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the value now.
    /// </summary>
    public string Current { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the value that is recommended.
    /// </summary>
    public string Recommended { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets why.
    /// </summary>
    public string Reason { get; set; } = string.Empty;
}
