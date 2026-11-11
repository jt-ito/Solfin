using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.MediaEncoding;

namespace Emby.Server.Implementations.Library.Segments;

/// <summary>
/// Reads the sound and the pictures of a file with ffmpeg.
/// </summary>
internal sealed class FfmpegSampleReader : IMediaSampleReader
{
    // A picture is shrunk to 9 by 8 grey pixels; each pixel brighter than the one next to it makes a bit (64 in all)
    private const int PictureWidth = 9;
    private const int PictureHeight = 8;

    private readonly IMediaEncoder _mediaEncoder;

    /// <summary>
    /// Initializes a new instance of the <see cref="FfmpegSampleReader"/> class.
    /// </summary>
    /// <param name="mediaEncoder">The media encoder, which knows where ffmpeg is.</param>
    public FfmpegSampleReader(IMediaEncoder mediaEncoder)
    {
        _mediaEncoder = mediaEncoder;
    }

    /// <inheritdoc />
    public async Task<short[]> ReadAudioAsync(string path, double startSeconds, double lengthSeconds, CancellationToken cancellationToken)
    {
        var bytes = await RunAsync(
            path,
            startSeconds,
            lengthSeconds,
            ["-map", "0:a:0", "-vn", "-sn", "-dn", "-ac", "1", "-ar", AudioFingerprint.SampleRate.ToString(CultureInfo.InvariantCulture), "-f", "s16le"],
            cancellationToken).ConfigureAwait(false);

        var samples = new short[bytes.Length / 2];
        Buffer.BlockCopy(bytes, 0, samples, 0, samples.Length * 2);
        return samples;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ulong>> ReadPicturesAsync(string path, double startSeconds, double lengthSeconds, CancellationToken cancellationToken)
    {
        var bytes = await RunAsync(
            path,
            startSeconds,
            lengthSeconds,
            ["-map", "0:v:0", "-an", "-sn", "-dn", "-vf", FormattableString.Invariant($"fps=1,scale={PictureWidth}:{PictureHeight}:flags=area,format=gray"), "-f", "rawvideo"],
            cancellationToken).ConfigureAwait(false);

        var frameSize = PictureWidth * PictureHeight;
        var hashes = new List<ulong>(bytes.Length / frameSize);
        for (var offset = 0; offset + frameSize <= bytes.Length; offset += frameSize)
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

    private async Task<byte[]> RunAsync(string path, double startSeconds, double lengthSeconds, string[] outputArguments, CancellationToken cancellationToken)
    {
        var info = new ProcessStartInfo
        {
            FileName = _mediaEncoder.EncoderPath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var argument in new[] { "-hide_banner", "-loglevel", "error", "-nostdin" })
        {
            info.ArgumentList.Add(argument);
        }

        // Seeking before the input is fast and accurate enough for fingerprints
        info.ArgumentList.Add("-ss");
        info.ArgumentList.Add(Math.Max(0, startSeconds).ToString("0.###", CultureInfo.InvariantCulture));
        info.ArgumentList.Add("-t");
        info.ArgumentList.Add(Math.Max(1, lengthSeconds).ToString("0.###", CultureInfo.InvariantCulture));
        info.ArgumentList.Add("-i");
        info.ArgumentList.Add(path);
        foreach (var argument in outputArguments)
        {
            info.ArgumentList.Add(argument);
        }

        info.ArgumentList.Add("pipe:1");

        using var process = new Process { StartInfo = info };
        process.Start();
        try
        {
            process.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Running at the normal priority is no reason to give up
        }

        using var registration = cancellationToken.Register(() =>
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

        return output.ToArray();
    }
}
