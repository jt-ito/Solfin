using System.Collections.Generic;

namespace Jellyfin.Api.Models.SeerrDtos;

/// <summary>
/// A Radarr or Sonarr destination server configured in Seerr.
/// </summary>
public class SeerrServiceServerDto
{
    /// <summary>
    /// Gets or sets the server id.
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// Gets or sets the server display name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether this is a 4K server.
    /// </summary>
    public bool Is4k { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this is the default server.
    /// </summary>
    public bool IsDefault { get; set; }

    /// <summary>
    /// Gets or sets the default quality profile id.
    /// </summary>
    public int? ActiveProfileId { get; set; }

    /// <summary>
    /// Gets or sets the default root folder path.
    /// </summary>
    public string? ActiveDirectory { get; set; }

    /// <summary>
    /// Gets or sets the available quality profiles.
    /// </summary>
    public IReadOnlyList<SeerrQualityProfileDto> Profiles { get; set; } = [];

    /// <summary>
    /// Gets or sets the available root folders.
    /// </summary>
    public IReadOnlyList<SeerrRootFolderDto> RootFolders { get; set; } = [];
}
