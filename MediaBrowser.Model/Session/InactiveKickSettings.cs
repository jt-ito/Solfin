namespace MediaBrowser.Model.Session;

/// <summary>
/// Settings for automatic and manual inactive player kicking.
/// </summary>
public class InactiveKickSettings
{
    /// <summary>
    /// Gets or sets a value indicating whether automatic inactive kicking is enabled.
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Gets or sets the inactive threshold in minutes.
    /// </summary>
    public int ThresholdMinutes { get; set; } = 30;
}
