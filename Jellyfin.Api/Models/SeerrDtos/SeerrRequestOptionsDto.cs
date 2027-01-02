using System.Collections.Generic;

namespace Jellyfin.Api.Models.SeerrDtos;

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
