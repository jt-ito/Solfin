namespace Jellyfin.Api.Models.PrivateLibraryDtos;

/// <summary>
/// The PIN that shows the private libraries.
/// </summary>
public class PrivateLibraryUnlockDto
{
    /// <summary>
    /// Gets or sets the PIN.
    /// </summary>
    public string Pin { get; set; } = string.Empty;
}
