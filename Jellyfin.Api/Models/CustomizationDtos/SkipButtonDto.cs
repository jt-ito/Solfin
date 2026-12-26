namespace Jellyfin.Api.Models.CustomizationDtos;

/// <summary>
/// How the skip button of the players behaves.
/// </summary>
public class SkipButtonDto
{
    /// <summary>
    /// Gets or sets after how many seconds it hides; 0 to let it stay.
    /// </summary>
    public int HideSeconds { get; set; } = 8;

    /// <summary>
    /// Gets or sets how many seconds before the end of what is skipped it hides.
    /// </summary>
    public int HideBeforeEndSeconds { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether intros are skipped without asking for users who did not choose.
    /// </summary>
    public bool AutoSkipIntros { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether credits are skipped without asking for users who did not choose.
    /// </summary>
    public bool AutoSkipCredits { get; set; }
}
