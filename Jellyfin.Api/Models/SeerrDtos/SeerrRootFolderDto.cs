namespace Jellyfin.Api.Models.SeerrDtos;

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
