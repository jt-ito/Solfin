namespace Jellyfin.Api.Models.HiddenContentDtos;

/// <summary>
/// Sets or changes the PIN that protects a user's hidden content.
/// </summary>
public class HiddenContentPinDto
{
    /// <summary>
    /// Gets or sets the new PIN: 4 to 8 digits.
    /// </summary>
    public string NewPin { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the current PIN, needed to change a PIN that is already set.
    /// </summary>
    public string? CurrentPin { get; set; }
}
