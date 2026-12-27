using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Jellyfin.Api.Helpers;
using Jellyfin.Api.Models.AutoConfigurationDtos;
using MediaBrowser.Common.Api;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.IO;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Model.Configuration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Api.Controllers;

/// <summary>
/// Finds out what the server runs on and suggests the settings that suit it, which an administrator can then apply.
/// </summary>
[Route("Toridame/AutoConfiguration")]
[Authorize(Policy = Policies.RequiresElevation)]
public class AutoConfigurationController : BaseJellyfinApiController
{
    private static readonly string[] _hwaccelsToAsk = ["cuda", "vaapi", "qsv", "videotoolbox", "d3d11va"];

    private readonly IServerConfigurationManager _configurationManager;
    private readonly IMediaEncoder _mediaEncoder;

    /// <summary>
    /// Initializes a new instance of the <see cref="AutoConfigurationController"/> class.
    /// </summary>
    /// <param name="configurationManager">Instance of the <see cref="IServerConfigurationManager"/> interface.</param>
    /// <param name="mediaEncoder">Instance of the <see cref="IMediaEncoder"/> interface.</param>
    public AutoConfigurationController(IServerConfigurationManager configurationManager, IMediaEncoder mediaEncoder)
    {
        _configurationManager = configurationManager;
        _mediaEncoder = mediaEncoder;
    }

    /// <summary>
    /// Gets what was found out about the machine, and the settings that differ from the best ones for it.
    /// </summary>
    /// <response code="200">The machine and the recommendations.</response>
    /// <returns>The machine and the recommendations.</returns>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<AutoConfigurationDto> Get()
    {
        var profile = Detect();
        return new AutoConfigurationDto
        {
            Profile = profile,
            Recommendations = AutoConfigurationHelper
                .Recommend(profile, _configurationManager.Configuration, _configurationManager.GetEncodingOptions())
                .ToArray()
        };
    }

    /// <summary>
    /// Applies recommendations and saves them.
    /// </summary>
    /// <param name="ids">The recommendations to apply. Without any, all of them are applied.</param>
    /// <response code="200">The recommendations that were applied.</response>
    /// <returns>The names of what was applied.</returns>
    [HttpPost("Apply")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<string>> Apply([FromBody] string[]? ids)
    {
        var encoding = _configurationManager.GetEncodingOptions();
        var applied = AutoConfigurationHelper.Apply(ids, Detect(), _configurationManager.Configuration, encoding);

        _configurationManager.SaveConfiguration();
        _configurationManager.SaveConfiguration("encoding", encoding);
        return Ok(applied);
    }

    /// <summary>
    /// Gets how much this machine does at the same time when that is left to the server, so that a page can warn about more.
    /// </summary>
    /// <response code="200">The numbers and what they are based on.</response>
    /// <returns>The numbers and what they are based on.</returns>
    [HttpGet("Limits")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<MachineLimitsDto> GetLimits()
    {
        // What was chosen for the others counts, as the numbers depend on each other
        var chosen = _configurationManager.Configuration.IntroDetectionOptions;
        return new MachineLimitsDto
        {
            Automatic = new Dictionary<string, int>
            {
                [nameof(chosen.FilesAtOnce)] = MachineLimits.FilesAtOnce(new()),
                [nameof(chosen.DecodersAtOnce)] = MachineLimits.DecodersAtOnce(new()),
                [nameof(chosen.SeasonsAtOnce)] = MachineLimits.SeasonsAtOnce(new() { FilesAtOnce = chosen.FilesAtOnce, DecodersAtOnce = chosen.DecodersAtOnce }),
                [nameof(chosen.FfmpegThreads)] = MachineLimits.FfmpegThreads(new() { DecodersAtOnce = chosen.DecodersAtOnce }),
                [nameof(TrickplayOptions.VideosAtOnce)] = MachineLimits.PreviewsAtOnce(new()),
                [nameof(ServerConfiguration.LibraryScanFanoutConcurrency)] = Math.Max(1, Environment.ProcessorCount - 3),
                [nameof(ServerConfiguration.ParallelImageEncodingLimit)] = Environment.ProcessorCount
            },
            DriveSpeeds = MachineLimits.DriveSpeeds.ToDictionary(s => s.Key.ToString(CultureInfo.InvariantCulture), s => (int)(s.Value / 1e6)),
            Threads = MachineLimits.Threads,
            MemoryGb = (int)Math.Round(MachineLimits.Memory / (double)(1 << 30)),
            GraphicsCard = MachineLimits.HasNvidia && _mediaEncoder.SupportsHwaccel("cuda")
        };
    }

    private SystemProfileDto Detect()
    {
        var os = OperatingSystem.IsLinux() ? "Linux" : OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : "Other";
        string? renderNode = null;
        var nvidia = false;

        if (OperatingSystem.IsLinux())
        {
            nvidia = CanOpen("/dev/nvidiactl") || CanOpen("/dev/nvidia0");

            // The device has to be usable by this process: ffmpeg runs as the same user, and a device it cannot open (the user is
            // not in the render group) makes every transcode fail.
            renderNode = Directory.Exists("/dev/dri")
                ? Directory.GetFileSystemEntries("/dev/dri", "renderD*").OrderBy(p => p, StringComparer.Ordinal).FirstOrDefault(CanOpen)
                : null;
        }

        return new SystemProfileDto
        {
            OperatingSystem = os,
            Architecture = RuntimeInformation.OSArchitecture.ToString(),
            CpuCores = Environment.ProcessorCount,
            MemoryMb = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024 * 1024),
            FfmpegHwaccels = _hwaccelsToAsk.Where(_mediaEncoder.SupportsHwaccel).ToArray(),
            NvidiaDevice = nvidia,
            RenderNode = renderNode,
            IntelDevice = OperatingSystem.IsLinux() && HasIntelGraphics()
        };
    }

    private static bool HasIntelGraphics()
        => Directory.Exists("/sys/class/drm")
            && Directory.EnumerateDirectories("/sys/class/drm", "renderD*").Any(e =>
            {
                var vendor = Path.Combine(e, "device", "vendor");
                return System.IO.File.Exists(vendor) && System.IO.File.ReadAllText(vendor).Trim() == "0x8086";
            });

    private static bool CanOpen(string path)
    {
        try
        {
            using var device = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
