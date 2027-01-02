using System.ComponentModel.DataAnnotations;

namespace Jellyfin.Api.Models.SyncPlayDtos;

/// <summary>
/// Host-only settings update for an active SyncPlay group.
/// </summary>
public class UpdateGroupSettingsDto
{
    /// <summary>
    /// Gets or sets the optional new group name.
    /// </summary>
    [StringLength(200, ErrorMessage = "Group name must not exceed 200 characters.")]
    public string? GroupName { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether joining requires a PIN.
    /// </summary>
    public bool? IsPrivate { get; set; }

    /// <summary>
    /// Gets or sets the join PIN when <see cref="IsPrivate"/> is enabled.
    /// </summary>
    [StringLength(32)]
    public string? Pin { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether all participants may control play, pause, and seek.
    /// </summary>
    public bool? AllowAllPlaybackControl { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether all participants may change the video or queue.
    /// </summary>
    public bool? AllowAllQueueControl { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether all participants may send reactions.
    /// </summary>
    public bool? AllowAllReactions { get; set; }
}
