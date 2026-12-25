using System;

namespace Jellyfin.Api.Models.AutoConfigurationDtos;

/// <summary>
/// The machine, and the settings that would suit it.
/// </summary>
public class AutoConfigurationDto
{
    /// <summary>
    /// Gets or sets what was found out about the machine.
    /// </summary>
    public SystemProfileDto Profile { get; set; } = new();

    /// <summary>
    /// Gets or sets the settings that differ from what is recommended.
    /// </summary>
    public AutoConfigurationRecommendationDto[] Recommendations { get; set; } = Array.Empty<AutoConfigurationRecommendationDto>();
}
