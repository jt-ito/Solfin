using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using MediaBrowser.Model.Configuration;

namespace MediaBrowser.Controller.IO;

/// <summary>
/// How much of the background work this machine does at the same time. A setting of 0 is automatic: what the processor, the
/// memory and the drives can take. Anything else is what the user wants, also when it is too much.
/// </summary>
public static class MachineLimits
{
    private static readonly ConcurrentDictionary<int, SemaphoreSlim> _turns = new();

    private static IReadOnlyDictionary<int, double> _driveSpeeds = new Dictionary<int, double>();

    /// <summary>
    /// Gets how many threads the processor has.
    /// </summary>
    public static int Threads => Environment.ProcessorCount;

    /// <summary>
    /// Gets how much memory there is for the server, in bytes.
    /// </summary>
    public static long Memory => GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;

    /// <summary>
    /// Gets a value indicating whether there is an Nvidia card. Ffmpeg says it supports cuda on computers without one too.
    /// </summary>
    public static bool HasNvidia { get; } = OperatingSystem.IsWindows()
        ? File.Exists(Path.Join(Environment.SystemDirectory, "nvcuda.dll"))
        : File.Exists("/dev/nvidiactl");

    /// <summary>
    /// Gets or sets how many bytes a second the slowest drive with videos read, by how many files at once; empty when it is not known yet.
    /// </summary>
    public static IReadOnlyDictionary<int, double> DriveSpeeds
    {
        get => Volatile.Read(ref _driveSpeeds);
        set => Volatile.Write(ref _driveSpeeds, value);
    }

    /// <summary>
    /// Gets how many files are read at the same time.
    /// </summary>
    /// <param name="options">The options.</param>
    /// <returns>The number, from 1 to 8.</returns>
    public static int FilesAtOnce(IntroDetectionOptions options)
        => options.FilesAtOnce > 0 ? Math.Min(options.FilesAtOnce, 8) : BestFilesAtOnce(DriveSpeeds);

    /// <summary>
    /// Gets how much is decoded at the same time.
    /// </summary>
    /// <param name="options">The options.</param>
    /// <returns>The number, from 1 to 16.</returns>
    public static int DecodersAtOnce(IntroDetectionOptions options)
        => options.DecodersAtOnce > 0 ? Math.Min(options.DecodersAtOnce, 16) : DecodersFor(Threads, Memory);

    /// <summary>
    /// Gets how many seasons are analyzed at the same time.
    /// </summary>
    /// <param name="options">The options.</param>
    /// <returns>The number, from 1 to 8.</returns>
    public static int SeasonsAtOnce(IntroDetectionOptions options)
        => options.SeasonsAtOnce > 0 ? Math.Min(options.SeasonsAtOnce, 8) : SeasonsFor(FilesAtOnce(options), DecodersAtOnce(options));

    /// <summary>
    /// Gets how many threads ffmpeg uses for each file.
    /// </summary>
    /// <param name="options">The options.</param>
    /// <returns>What they say, or else the processor is shared between what is decoded at the same time.</returns>
    public static int FfmpegThreads(IntroDetectionOptions options)
        => options.FfmpegThreads > 0 ? options.FfmpegThreads : (int)Math.Ceiling((double)Threads / DecodersAtOnce(options));

    /// <summary>
    /// Gets how many videos get their seek previews at the same time.
    /// </summary>
    /// <param name="options">The options.</param>
    /// <returns>The number, from 1 to 8.</returns>
    public static int PreviewsAtOnce(TrickplayOptions options)
        => options.VideosAtOnce > 0 ? Math.Min(options.VideosAtOnce, 8) : PreviewsFor(Threads, Memory);

    /// <summary>
    /// Gets what has to be held while a file is read by background work, so that different tasks take turns too.
    /// </summary>
    /// <param name="options">The options.</param>
    /// <returns>The semaphore, the same one for everybody.</returns>
    public static SemaphoreSlim ReadTurns(IntroDetectionOptions options) => ReadTurns(FilesAtOnce(options));

    /// <summary>
    /// Gets what has to be held while a file is read by background work, so that different tasks take turns too.
    /// </summary>
    /// <param name="filesAtOnce">How many files are read at the same time.</param>
    /// <returns>The semaphore, the same one for everybody with that number.</returns>
    public static SemaphoreSlim ReadTurns(int filesAtOnce) => _turns.GetOrAdd(filesAtOnce, n => new SemaphoreSlim(n));

    /// <summary>
    /// Picks how many files to read at once. More of them has to be clearly faster, as it is also harder on the drive.
    /// </summary>
    /// <param name="speeds">The measured speeds, by how many files at once.</param>
    /// <returns>The number; 1 when nothing was measured.</returns>
    public static int BestFilesAtOnce(IReadOnlyDictionary<int, double> speeds)
    {
        var best = 1;
        foreach (var (files, speed) in speeds.OrderBy(s => s.Key))
        {
            if (speeds.TryGetValue(best, out var before) && speed > before * 1.2)
            {
                best = files;
            }
        }

        return best;
    }

    /// <summary>
    /// Two threads and two gigabytes for each.
    /// </summary>
    /// <param name="threads">How many threads the processor has.</param>
    /// <param name="memory">How much memory there is, in bytes.</param>
    /// <returns>How much is decoded at the same time.</returns>
    public static int DecodersFor(int threads, long memory) => (int)Math.Clamp(Math.Min(threads / 2, memory >> 31), 1, 8);

    /// <summary>
    /// One season more than are read, as the pictures of one can be compared while another is read.
    /// </summary>
    /// <param name="files">How many files are read at the same time.</param>
    /// <param name="decoders">How much is decoded at the same time.</param>
    /// <returns>How many seasons are analyzed at the same time.</returns>
    public static int SeasonsFor(int files, int decoders) => Math.Clamp(Math.Min(files + 1, decoders), 1, 4);

    /// <summary>
    /// Four threads and two gigabytes for each.
    /// </summary>
    /// <param name="threads">How many threads the processor has.</param>
    /// <param name="memory">How much memory there is, in bytes.</param>
    /// <returns>How many videos get their seek previews at the same time.</returns>
    public static int PreviewsFor(int threads, long memory) => (int)Math.Clamp(Math.Min(threads / 4, memory >> 31), 1, 3);
}
