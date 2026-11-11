namespace Jellyfin.Api.Models.TmdbExtrasDtos;

/// <summary>
/// A service a title can be watched on.
/// </summary>
public class ElsewhereProviderDto
{
    /// <summary>
    /// Gets or sets the name of the service.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the path of the logo on TMDb's image server, or null.
    /// </summary>
    public string? LogoPath { get; set; }
}
