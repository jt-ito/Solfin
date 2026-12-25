using System;

namespace Jellyfin.Api.Models.AutoConfigurationDtos;

/// <summary>
/// What was found out about the machine the server runs on.
/// </summary>
public class SystemProfileDto
{
    /// <summary>
    /// Gets or sets the operating system: Linux, Windows, macOS or something else.
    /// </summary>
    public string OperatingSystem { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the processor architecture, for example X64 or Arm64.
    /// </summary>
    public string Architecture { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the number of processor cores the server may use.
    /// </summary>
    public int CpuCores { get; set; }

    /// <summary>
    /// Gets or sets the memory the server may use, in megabytes (the limit of the container when it runs in one).
    /// </summary>
    public long MemoryMb { get; set; }

    /// <summary>
    /// Gets or sets the hardware acceleration methods the installed ffmpeg knows.
    /// </summary>
    public string[] FfmpegHwaccels { get; set; } = Array.Empty<string>();

    /// <summary>
    /// Gets or sets a value indicating whether an NVIDIA graphics device is present (Linux).
    /// </summary>
    public bool NvidiaDevice { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether there is an Intel graphics device, which Quick Sync needs.
    /// </summary>
    public bool IntelDevice { get; set; }

    /// <summary>
    /// Gets or sets the first render node of an Intel or AMD graphics device, for example /dev/dri/renderD128 (Linux), or null.
    /// </summary>
    public string? RenderNode { get; set; }
}
