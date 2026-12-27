using System.Collections.Generic;

namespace Jellyfin.Api.Models.AutoConfigurationDtos;

/// <summary>
/// What this machine does at the same time when a setting is automatic.
/// </summary>
public class MachineLimitsDto
{
    /// <summary>
    /// Gets or sets the automatic numbers, by the name of the setting.
    /// </summary>
    public required IReadOnlyDictionary<string, int> Automatic { get; set; }

    /// <summary>
    /// Gets or sets how many megabytes a second the drive read, by how many files at once; empty when it is not known yet.
    /// </summary>
    public required IReadOnlyDictionary<string, int> DriveSpeeds { get; set; }

    /// <summary>
    /// Gets or sets how many threads the processor has.
    /// </summary>
    public int Threads { get; set; }

    /// <summary>
    /// Gets or sets how many gigabytes of memory there are for the server.
    /// </summary>
    public int MemoryGb { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether there is a graphics card that the detection can use.
    /// </summary>
    public bool GraphicsCard { get; set; }
}
