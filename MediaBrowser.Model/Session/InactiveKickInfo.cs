using System;

namespace MediaBrowser.Model.Session;

/// <summary>
/// Information about an admin-initiated inactive player kick.
/// </summary>
public class InactiveKickInfo
{
    /// <summary>
    /// Gets or sets the formatted inactive duration text.
    /// </summary>
    public string DurationText { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the item identifier that was playing when kicked.
    /// </summary>
    public Guid? ItemId { get; set; }

    /// <summary>
    /// Gets or sets the playback position ticks when kicked.
    /// </summary>
    public long? PositionTicks { get; set; }
}
