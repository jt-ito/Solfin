using System;

namespace Jellyfin.Api.Models.PrivateLibraryDtos;

/// <summary>
/// Whether a user has private libraries and whether they are showing right now. Names are never part of this.
/// </summary>
public class PrivateLibraryStatusDto
{
    /// <summary>
    /// Gets or sets a value indicating whether the user has any private library.
    /// </summary>
    public bool Active { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the private libraries are showing.
    /// </summary>
    public bool Unlocked { get; set; }

    /// <summary>
    /// Gets or sets when the private libraries hide again, while they are showing.
    /// </summary>
    public DateTime? UnlockedUntil { get; set; }
}
