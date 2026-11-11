using System;

namespace MediaBrowser.Model.Configuration;

/// <summary>
/// What the server says about maintenance right now.
/// </summary>
public class MaintenanceStatus
{
    /// <summary>
    /// Gets or sets a value indicating whether the server is in maintenance now.
    /// </summary>
    public bool Active { get; set; }

    /// <summary>
    /// Gets or sets when the next scheduled maintenance starts (UTC), if none is going on and one is scheduled.
    /// </summary>
    public DateTime? StartsAt { get; set; }

    /// <summary>
    /// Gets or sets when the maintenance that is going on ends (UTC). Empty when it lasts until it is switched off.
    /// </summary>
    public DateTime? EndsAt { get; set; }

    /// <summary>
    /// Gets or sets the message to show people.
    /// </summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether only administrators may use the server during maintenance.
    /// </summary>
    public bool LocksOutUsers { get; set; }
}
