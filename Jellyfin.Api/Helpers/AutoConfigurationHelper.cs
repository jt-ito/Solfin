using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Jellyfin.Api.Models.AutoConfigurationDtos;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Api.Helpers;

/// <summary>
/// Works out which settings suit a machine, apart from the controller so it can be tested. It only suggests; it only
/// suggests another hardware acceleration than the chosen one when the chosen one cannot work on the machine.
/// </summary>
public static class AutoConfigurationHelper
{
    // Below this much memory the work that runs side by side is kept to one at a time.
    private const long LowMemoryMb = 2048;

    private static bool Has(SystemProfileDto profile, string method)
        => profile.FfmpegHwaccels.Contains(method, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Works out the hardware acceleration that can be used, or none.
    /// </summary>
    /// <param name="profile">The machine.</param>
    /// <returns>The type and, for VAAPI, the device.</returns>
    public static (HardwareAccelerationType Type, string? Device) DetectHardware(SystemProfileDto profile)
    {
        if (string.Equals(profile.OperatingSystem, "macOS", StringComparison.Ordinal) && Has(profile, "videotoolbox"))
        {
            return (HardwareAccelerationType.videotoolbox, null);
        }

        if (string.Equals(profile.OperatingSystem, "Linux", StringComparison.Ordinal))
        {
            if (profile.NvidiaDevice && Has(profile, "cuda"))
            {
                return (HardwareAccelerationType.nvenc, null);
            }

            if (profile.RenderNode is not null && Has(profile, "vaapi"))
            {
                return (HardwareAccelerationType.vaapi, profile.RenderNode);
            }
        }

        // Windows has no reliable way to tell whether a graphics device is there, so nothing is suggested.
        return (HardwareAccelerationType.none, null);
    }

    // A choice made for another machine, for example Intel Quick Sync on a computer with no Intel graphics
    private static bool CannotWork(SystemProfileDto profile, HardwareAccelerationType type)
        => string.Equals(profile.OperatingSystem, "Linux", StringComparison.Ordinal)
            && ((type == HardwareAccelerationType.qsv && !profile.IntelDevice)
                || (type == HardwareAccelerationType.nvenc && !profile.NvidiaDevice));

    private static int Parallel(SystemProfileDto profile, int most)
        => profile.MemoryMb < LowMemoryMb ? 1 : Math.Clamp(profile.CpuCores / 2, 1, most);

    private static AutoConfigurationRecommendationDto Rec(string id, string label, object current, object recommended, string reason) => new()
    {
        Id = id,
        Label = label,
        Current = Convert.ToString(current, CultureInfo.InvariantCulture) ?? string.Empty,
        Recommended = Convert.ToString(recommended, CultureInfo.InvariantCulture) ?? string.Empty,
        Reason = reason
    };

    /// <summary>
    /// Lists what differs from the best settings for the machine.
    /// </summary>
    /// <param name="profile">The machine.</param>
    /// <param name="config">The server configuration.</param>
    /// <param name="encoding">The transcoding options.</param>
    /// <returns>The recommendations, none when the settings already suit the machine.</returns>
    public static IReadOnlyList<AutoConfigurationRecommendationDto> Recommend(SystemProfileDto profile, ServerConfiguration config, EncodingOptions encoding)
    {
        var list = new List<AutoConfigurationRecommendationDto>();
        var (hardware, _) = DetectHardware(profile);
        var effective = encoding.HardwareAccelerationType;

        if (hardware != HardwareAccelerationType.none && CannotWork(profile, effective))
        {
            effective = hardware;
            list.Add(Rec("hwaccel", "Hardware acceleration", encoding.HardwareAccelerationType, hardware, "The chosen method needs a graphics device this machine does not have, so the work falls back to the processor."));
        }
        else if (effective == HardwareAccelerationType.none && hardware != HardwareAccelerationType.none)
        {
            effective = hardware;
            list.Add(Rec("hwaccel", "Hardware acceleration", encoding.HardwareAccelerationType, hardware, "A graphics device that ffmpeg can use was found, which takes transcoding off the processor."));
        }

        if (effective != HardwareAccelerationType.none)
        {
            if (!encoding.EnableHardwareEncoding)
            {
                list.Add(Rec("hwEncoding", "Hardware encoding", encoding.EnableHardwareEncoding, true, "Encodes on the graphics device too, not only decodes."));
            }

            if (!encoding.EnableTonemapping && effective != HardwareAccelerationType.videotoolbox)
            {
                list.Add(Rec("tonemapping", "HDR tone mapping", encoding.EnableTonemapping, true, "HDR video looks washed out on screens that are not HDR without it, and the graphics device does it cheaply."));
            }
        }
        else if (profile.CpuCores <= 4 && encoding.EncoderPreset == EncoderPreset.auto)
        {
            list.Add(Rec("encoderPreset", "Encoder preset", encoding.EncoderPreset, EncoderPreset.veryfast, "Few processor cores and no graphics device: a faster preset keeps transcoding in real time."));
        }

        if (profile.CpuCores <= 4 && !encoding.EnableThrottling)
        {
            list.Add(Rec("throttling", "Throttle transcodes", encoding.EnableThrottling, true, "Few processor cores: transcodes stop running far ahead of the player."));
        }

        var scan = Parallel(profile, 8);
        if (config.LibraryScanFanoutConcurrency != scan)
        {
            list.Add(Rec("scanConcurrency", "Library scan parallelism", config.LibraryScanFanoutConcurrency, scan, "Matched to the processor cores and memory."));
        }

        var refresh = Parallel(profile, 6);
        if (config.LibraryMetadataRefreshConcurrency != refresh)
        {
            list.Add(Rec("refreshConcurrency", "Metadata refresh parallelism", config.LibraryMetadataRefreshConcurrency, refresh, "Matched to the processor cores and memory."));
        }

        var images = Parallel(profile, 8);
        if (config.ParallelImageEncodingLimit != images)
        {
            list.Add(Rec("imageEncoding", "Parallel image encoding", config.ParallelImageEncodingLimit, images, "Matched to the processor cores and memory."));
        }

        return list;
    }

    /// <summary>
    /// Applies the chosen recommendations.
    /// </summary>
    /// <param name="ids">The recommendations to apply; null or empty for all of them.</param>
    /// <param name="profile">The machine.</param>
    /// <param name="config">The server configuration, which is changed.</param>
    /// <param name="encoding">The transcoding options, which are changed.</param>
    /// <returns>The recommendations that were applied.</returns>
    public static IReadOnlyList<string> Apply(IReadOnlyCollection<string>? ids, SystemProfileDto profile, ServerConfiguration config, EncodingOptions encoding)
    {
        var applied = new List<string>();
        var (hardware, device) = DetectHardware(profile);

        // Worked out first, so every recommendation is judged against the settings as they were
        foreach (var rec in Recommend(profile, config, encoding))
        {
            if (ids is { Count: > 0 } && !ids.Contains(rec.Id, StringComparer.Ordinal))
            {
                continue;
            }

            switch (rec.Id)
            {
                case "hwaccel":
                    encoding.HardwareAccelerationType = hardware;
                    if (device is not null)
                    {
                        encoding.VaapiDevice = device;
                    }

                    break;
                case "hwEncoding":
                    encoding.EnableHardwareEncoding = true;
                    break;
                case "tonemapping":
                    encoding.EnableTonemapping = true;
                    break;
                case "encoderPreset":
                    encoding.EncoderPreset = EncoderPreset.veryfast;
                    break;
                case "throttling":
                    encoding.EnableThrottling = true;
                    break;
                case "scanConcurrency":
                    config.LibraryScanFanoutConcurrency = int.Parse(rec.Recommended, CultureInfo.InvariantCulture);
                    break;
                case "refreshConcurrency":
                    config.LibraryMetadataRefreshConcurrency = int.Parse(rec.Recommended, CultureInfo.InvariantCulture);
                    break;
                case "imageEncoding":
                    config.ParallelImageEncodingLimit = int.Parse(rec.Recommended, CultureInfo.InvariantCulture);
                    break;
                default:
                    continue;
            }

            applied.Add(rec.Id);
        }

        return applied;
    }
}
