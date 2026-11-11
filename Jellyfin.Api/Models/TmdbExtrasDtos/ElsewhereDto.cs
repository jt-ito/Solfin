using System.Collections.Generic;

namespace Jellyfin.Api.Models.TmdbExtrasDtos;

/// <summary>
/// Where a title can be watched in one country.
/// </summary>
public class ElsewhereDto
{
    /// <summary>
    /// Gets or sets the country the answer is for, like US.
    /// </summary>
    public string Country { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the TMDb page that lists the services, or null.
    /// </summary>
    public string? Link { get; set; }

    /// <summary>
    /// Gets or sets the services that stream it.
    /// </summary>
    public IReadOnlyList<ElsewhereProviderDto> Stream { get; set; } = [];

    /// <summary>
    /// Gets or sets the services that stream it for free, with or without ads.
    /// </summary>
    public IReadOnlyList<ElsewhereProviderDto> Free { get; set; } = [];

    /// <summary>
    /// Gets or sets the services that rent it.
    /// </summary>
    public IReadOnlyList<ElsewhereProviderDto> Rent { get; set; } = [];

    /// <summary>
    /// Gets or sets the services that sell it.
    /// </summary>
    public IReadOnlyList<ElsewhereProviderDto> Buy { get; set; } = [];
}
