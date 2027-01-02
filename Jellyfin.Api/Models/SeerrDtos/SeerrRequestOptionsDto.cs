using System.Collections.Generic;

namespace Jellyfin.Api.Models.SeerrDtos;

/// <summary>
/// A quality profile on a Radarr or Sonarr server in Seerr.
/// </summary>
public class SeerrQualityProfileDto
{
    /// <summary>
    /// Gets or sets the profile id.
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// Gets or sets the profile name.
    /// </summary>
    public string Name { get; set; } = string.Empty;
}

/// <summary>
/// A root folder on a Radarr or Sonarr server in Seerr.
/// </summary>
public class SeerrRootFolderDto
{
    /// <summary>
    /// Gets or sets the root folder id.
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// Gets or sets the folder path.
    /// </summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the free space in bytes, if reported.
    /// </summary>
    public long? FreeSpace { get; set; }
}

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

/// <summary>
/// Available destination servers, quality profiles, and root folders for requesting a title.
/// </summary>
public class SeerrRequestOptionsDto
{
    /// <summary>
    /// Gets or sets a value indicating whether Seerr is enabled.
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Gets or sets the configured servers for the requested media type.
    /// </summary>
    public IReadOnlyList<SeerrServiceServerDto> Servers { get; set; } = [];
}
