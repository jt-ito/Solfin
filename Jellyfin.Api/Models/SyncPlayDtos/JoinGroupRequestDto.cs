using System;
using System.ComponentModel.DataAnnotations;

namespace Jellyfin.Api.Models.SyncPlayDtos;

/// <summary>
/// Class JoinGroupRequestDto.
/// </summary>
public class JoinGroupRequestDto
{
    /// <summary>
    /// Gets or sets the group identifier.
    /// </summary>
    /// <value>The identifier of the group to join.</value>
    public Guid GroupId { get; set; }

    /// <summary>
    /// Gets or sets the optional join PIN for private groups.
    /// </summary>
    [StringLength(32)]
    public string? Pin { get; set; }
}
