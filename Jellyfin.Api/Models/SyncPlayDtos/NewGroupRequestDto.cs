using System.ComponentModel.DataAnnotations;

namespace Jellyfin.Api.Models.SyncPlayDtos;

/// <summary>
/// Class NewGroupRequestDto.
/// </summary>
public class NewGroupRequestDto
{
    /// <summary>
    /// Initializes a new instance of the <see cref="NewGroupRequestDto"/> class.
    /// </summary>
    public NewGroupRequestDto()
    {
        GroupName = string.Empty;
    }

    /// <summary>
    /// Gets or sets the group name.
    /// </summary>
    /// <value>The name of the new group.</value>
    [StringLength(200, ErrorMessage = "Group name must not exceed 200 characters.")]
    public string GroupName { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether joining requires a PIN.
    /// </summary>
    public bool IsPrivate { get; set; }

    /// <summary>
    /// Gets or sets the optional join PIN when <see cref="IsPrivate"/> is true.
    /// </summary>
    [StringLength(32)]
    public string? Pin { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether all participants may control playback.
    /// </summary>
    public bool AllowAllPlaybackControl { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether all participants may change the queue.
    /// </summary>
    public bool AllowAllQueueControl { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether all participants may send reactions.
    /// </summary>
    public bool AllowAllReactions { get; set; } = true;
}
