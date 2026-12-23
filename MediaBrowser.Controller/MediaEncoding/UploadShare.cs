using System;
using System.Text.RegularExpressions;
using MediaBrowser.Model.Configuration;

namespace MediaBrowser.Controller.MediaEncoding;

/// <summary>
/// The most a remote video stream may use, so that the viewers share the upload. The idea follows the Adaptive Bitrate
/// plugin (https://github.com/adiberk/jellyfin-plugin-adaptive-bitrate); the code is our own.
/// </summary>
public static partial class UploadShare
{
    /// <summary>
    /// What is left of the upload, kept between the least and the most this kind of device gets.
    /// </summary>
    /// <param name="options">The settings.</param>
    /// <param name="client">The name of the app.</param>
    /// <param name="device">The name of the device.</param>
    /// <param name="usedByOthers">The bits per second the other remote streams use.</param>
    /// <returns>Bits per second, or <c>null</c> when nothing is to be limited.</returns>
    public static int? Limit(AdaptiveBitrateOptions options, string? client, string? device, long usedByOthers)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!options.Enabled || options.UploadMbps <= 0)
        {
            return null;
        }

        var name = client + " " + device;
        var (max, min) = TvRegex().IsMatch(name) ? (options.TvMaxMbps, options.TvMinMbps)
            : TabletRegex().IsMatch(name) ? (options.TabletMaxMbps, options.TabletMinMbps)
            : PhoneRegex().IsMatch(name) ? (options.PhoneMaxMbps, options.PhoneMinMbps)
            : (options.WebMaxMbps, options.WebMinMbps);

        var shareable = options.UploadMbps * (100 - Math.Clamp(options.ReservePercent, 0, 90)) / 100;
        var free = shareable - (usedByOthers / 1e6);

        // A minimum above the maximum counts as the maximum, and never less than a picture can be made with
        var mbps = Math.Max(Math.Min(free, max), Math.Min(min, max));
        return (int)Math.Min(Math.Max(mbps, 0.3) * 1e6, int.MaxValue);
    }

    [GeneratedRegex(@"android ?tv|apple ?tv|tvos|fire ?tv|google ?tv|chromecast|roku|kodi|tizen|webos|shield|xbox|playstation|\btv\b", RegexOptions.IgnoreCase)]
    private static partial Regex TvRegex();

    [GeneratedRegex("ipad|tablet", RegexOptions.IgnoreCase)]
    private static partial Regex TabletRegex();

    [GeneratedRegex(@"iphone|\bios\b|android|mobile|findroid|streamyfin", RegexOptions.IgnoreCase)]
    private static partial Regex PhoneRegex();
}
