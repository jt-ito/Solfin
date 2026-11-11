using System;

namespace Jellyfin.Api.Models.PrivateLibraryDtos;

/// <summary>
/// A library a user made private.
/// </summary>
public class PrivateLibraryDto
{
    /// <summary>
    /// Gets or sets the library id.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the library name.
    /// </summary>
    public string Name { get; set; } = string.Empty;
}
