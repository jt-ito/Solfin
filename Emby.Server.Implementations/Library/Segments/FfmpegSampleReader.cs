using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Model.Configuration;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.Library.Segments;

/// <summary>
/// Reads the sound and the pictures of a file with ffmpeg.
/// </summary>
internal sealed class FfmpegSampleReader : IMediaSampleReader
{
    // A picture is shrunk to 9 by 8 grey pixels; each pixel brighter than the one next to it makes a bit (64 in all)
    private const int PictureWidth = 9;
    private const int PictureHeight = 8;

    // More of one file than this share of the memory is not read ahead
    private const int MemoryShare = 16;

    private readonly IMediaEncoder _mediaEncoder;
    private readonly IntroDetectionOptions _options;
    private readonly ILogger _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="FfmpegSampleReader"/> class.
    /// </summary>
    /// <param name="mediaEncoder">The media encoder, which knows where ffmpeg is.</param>
    /// <param name="options">The options; how ffmpeg is run is part of them.</param>
    /// <param name="logger">The logger.</param>
    public FfmpegSampleReader(IMediaEncoder mediaEncoder, IntroDetectionOptions options, ILogger logger)
    {
        _mediaEncoder = mediaEncoder;
        _options = options;
        _logger = logger;
    }

    /// <summary>
    /// Whether the graphics card decodes the pictures.
    /// </summary>
    /// <param name="options">The options.</param>
    /// <param name="mediaEncoder">The media encoder.</param>
    /// <returns>Whether it does.</returns>
    public static bool UsesCard(IntroDetectionOptions options, IMediaEncoder mediaEncoder)
        => options.HardwareDecoding && mediaEncoder.SupportsHwaccel("cuda");

    /// <summary>
    /// How much is decoded at the same time.
    /// </summary>
    /// <param name="options">The options.</param>
    /// <returns>What they say, or else what this computer can take: two threads and two gigabytes for each.</returns>
    public static int DecodersAtOnce(IntroDetectionOptions options)
        => DecodersAtOnce(options.DecodersAtOnce, Environment.ProcessorCount, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);

    /// <summary>
    /// How much is decoded at the same time.
    /// </summary>
    /// <param name="wanted">What the options say; 0 for automatic.</param>
    /// <param name="cores">How many threads the processor has.</param>
    /// <param name="memory">How much memory there is, in bytes.</param>
    /// <returns>The number, from 1 to 16.</returns>
    internal static int DecodersAtOnce(int wanted, int cores, long memory)
        => wanted > 0 ? Math.Min(wanted, 16) : (int)Math.Clamp(Math.Min(cores / 2, memory >> 31), 1, 8);

    /// <inheritdoc />
    public async Task<bool> WarmAsync(string path, double from, double to, CancellationToken cancellationToken)
    {
        try
        {
            var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1, FileOptions.Asynchronous | FileOptions.SequentialScan);
            await using (file.ConfigureAwait(false))
            {
                // Not every minute takes as many bytes, so a little more on both sides
                const double Margin = 0.02;
                var position = (long)(file.Length * Math.Max(0, from - Margin));
                var left = (long)(file.Length * Math.Min(1, to + Margin)) - position;
                if (left > GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / MemoryShare)
                {
                    return false;
                }

                file.Position = position;
                var buffer = ArrayPool<byte>.Shared.Rent(1 << 20);
                try
                {
                    int read;
                    while (left > 0 && (read = await file.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                    {
                        left -= read;
                    }
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(buffer);
                }

                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Ffmpeg says what is wrong with it
            return false;
        }
    }

    /// <inheritdoc />
    public async Task<short[]> ReadAudioAsync(string path, double startSeconds, double lengthSeconds, int stream, CancellationToken cancellationToken)
    {
        var bytes = await RunAsync(
            path,
            startSeconds,
            lengthSeconds,
            [],
            ["-map", FormattableString.Invariant($"0:a:{stream}"), "-vn", "-sn", "-dn", "-ac", "1", "-ar", AudioFingerprint.SampleRate.ToString(CultureInfo.InvariantCulture), "-f", "s16le"],
            cancellationToken).ConfigureAwait(false);

        var samples = new short[bytes.Length / 2];
        Buffer.BlockCopy(bytes, 0, samples, 0, samples.Length * 2);
        return samples;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ulong>> ReadPicturesAsync(string path, double startSeconds, double lengthSeconds, int perSecond, CancellationToken cancellationToken)
    {
        const string Shrink = "scale=9:8:flags=area,format=gray";
        const int FrameSize = PictureWidth * PictureHeight;
        Task<byte[]> Read(string[] decoding, string shrink) => RunAsync(
            path,
            startSeconds,
            lengthSeconds,
            decoding,
            ["-map", "0:v:0", "-an", "-sn", "-dn", "-vf", FormattableString.Invariant($"fps={perSecond},{shrink}"), "-f", "rawvideo"],
            cancellationToken);

        // Half of the pictures of most videos are not needed to decode the others; without them it takes about half the time
        string[] fewer = ["-skip_frame", "noref"];

        // Shrinking on the card as well is what makes it fast: the large pictures never leave it
        var bytes = UsesCard(_options, _mediaEncoder)
            ? await Read([.. fewer, "-hwaccel", "cuda", "-hwaccel_output_format", "cuda"], "scale_cuda=72:64:format=yuv420p,hwdownload,format=yuv420p," + Shrink).ConfigureAwait(false)
            : [];

        // Not every card can decode every video
        if (bytes.Length < lengthSeconds * perSecond * FrameSize / 2)
        {
            bytes = await Read(fewer, Shrink).ConfigureAwait(false);
        }

        var hashes = new List<ulong>(bytes.Length / FrameSize);
        for (var offset = 0; offset + FrameSize <= bytes.Length; offset += FrameSize)
        {
            ulong hash = 0;
            var bit = 0;
            for (var y = 0; y < PictureHeight; y++)
            {
                for (var x = 0; x < PictureWidth - 1; x++)
                {
                    if (bytes[offset + (y * PictureWidth) + x] > bytes[offset + (y * PictureWidth) + x + 1])
                    {
                        hash |= 1UL << bit;
                    }

                    bit++;
                }
            }

            hashes.Add(hash);
        }

        return hashes;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<double>> ReadDarknessAsync(string path, double startSeconds, double lengthSeconds, int threshold, bool exact, CancellationToken cancellationToken)
    {
        const int FrameSize = 64 * 36;
        var bytes = await RunAsync(
            path,
            startSeconds,
            lengthSeconds,
            exact ? Decoding() : [.. Decoding(), "-skip_frame", "nokey"],
            ["-map", "0:v:0", "-an", "-sn", "-dn", "-vf", "fps=1:start_time=0,scale=64:36:flags=area,format=gray", "-f", "rawvideo"],
            cancellationToken).ConfigureAwait(false);

        var result = new List<double>(bytes.Length / FrameSize);
        for (var offset = 0; offset + FrameSize <= bytes.Length; offset += FrameSize)
        {
            var black = 0;
            foreach (var pixel in bytes.AsSpan(offset, FrameSize))
            {
                black += pixel <= threshold ? 1 : 0;
            }

            result.Add(100d * black / FrameSize);
        }

        // The last picture stays until the end
        while (result.Count > 0 && result.Count < (int)lengthSeconds)
        {
            result.Add(result[^1]);
        }

        return result;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<double>> ReadKeyframesAsync(string path, double startSeconds, double endSeconds, CancellationToken cancellationToken)
    {
        var bytes = await RunAsync(
            _mediaEncoder.ProbePath,
            [
                "-v", "error",
                "-select_streams", "v:0",
                "-read_intervals", FormattableString.Invariant($"{Math.Max(0, startSeconds):0.###}%{endSeconds:0.###}"),
                "-show_entries", "packet=pts_time,flags",
                "-of", "csv=p=0",
                path
            ],
            cancellationToken).ConfigureAwait(false);

        var result = new List<double>();
        foreach (var line in Encoding.ASCII.GetString(bytes).Split('\n'))
        {
            var parts = line.Split(',');
            if (parts.Length > 1 && parts[1].StartsWith('K') && double.TryParse(parts[0], CultureInfo.InvariantCulture, out var time))
            {
                result.Add(time);
            }
        }

        return result;
    }

    private string[] Decoding() => _options.HardwareDecoding ? ["-hwaccel", "auto"] : [];

    private Task<byte[]> RunAsync(string path, double startSeconds, double lengthSeconds, string[] inputArguments, string[] outputArguments, CancellationToken cancellationToken)
    {
        // Left to itself every ffmpeg takes the whole processor
        var share = (int)Math.Ceiling((double)Environment.ProcessorCount / DecodersAtOnce(_options));
        string[] threads = ["-threads", (_options.FfmpegThreads > 0 ? _options.FfmpegThreads : share).ToString(CultureInfo.InvariantCulture)];
        return RunAsync(
            _mediaEncoder.EncoderPath,
            [
                "-hide_banner", "-loglevel", "error", "-nostdin",
                .. threads,
                .. inputArguments,

                // Seeking before the input is fast and accurate enough for fingerprints
                "-ss", Math.Max(0, startSeconds).ToString("0.###", CultureInfo.InvariantCulture),
                "-t", Math.Max(1, lengthSeconds).ToString("0.###", CultureInfo.InvariantCulture),
                "-i", path,
                .. outputArguments,
                "pipe:1"
            ],
            cancellationToken);
    }

    private async Task<byte[]> RunAsync(string program, IEnumerable<string> arguments, CancellationToken cancellationToken)
    {
        var info = new ProcessStartInfo(program, arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = new Process { StartInfo = info };
        process.Start();
        try
        {
            process.PriorityClass = _options.ProcessPriority;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Running at the normal priority is no reason to give up
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (_options.ReadTimeoutSeconds > 0)
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(_options.ReadTimeoutSeconds));
        }

        using var registration = timeout.Token.Register(() =>
        {
            try
            {
                process.Kill(true);
            }
            catch (InvalidOperationException)
            {
                // It had finished already
            }
        });

        // Both pipes have to be read, or ffmpeg stops when one of them is full
        var errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
        using var output = new MemoryStream();
        await process.StandardOutput.BaseStream.CopyToAsync(output, CancellationToken.None).ConfigureAwait(false);
        await errors.ConfigureAwait(false);
        await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        if (timeout.IsCancellationRequested)
        {
            _logger.LogWarning("Reading a file took longer than {Seconds} seconds and was given up: {Arguments}", _options.ReadTimeoutSeconds, info.ArgumentList);
            return [];
        }

        return output.ToArray();
    }
}
