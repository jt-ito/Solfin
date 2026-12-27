using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.IO;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Win32.SafeHandles;

namespace Emby.Server.Implementations.EntryPoints;

/// <summary>
/// Finds out, once after every start, whether the drives with the videos are faster or slower when several files are read at
/// once. That is measured, as the kind of drive says little for network shares, arrays and drives behind a container.
/// </summary>
public sealed class DriveSpeedHost : BackgroundService
{
    private const int FilesToRead = 8;
    private const int PartSize = 16 << 20;

    // Slower than this and it is stopped; reading more at once is not going to be a good idea there
    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(40);

    private static readonly int[] _atOnce = [1, 2, 4];

    private readonly ILibraryManager _libraryManager;
    private readonly ITranscodeManager _transcodeManager;
    private readonly ILogger<DriveSpeedHost> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="DriveSpeedHost"/> class.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="transcodeManager">The transcode manager.</param>
    /// <param name="logger">The logger.</param>
    public DriveSpeedHost(ILibraryManager libraryManager, ITranscodeManager transcodeManager, ILogger<DriveSpeedHost> logger)
    {
        _libraryManager = libraryManager;
        _transcodeManager = transcodeManager;
        _logger = logger;
    }

    /// <summary>
    /// Reads parts of files, the same amount for every number of files at once.
    /// </summary>
    /// <param name="paths">Files that are large enough.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The bytes a second, by how many files were read at once.</returns>
    internal static async Task<Dictionary<int, double>> MeasureAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        var speeds = new Dictionary<int, double>();
        var next = 0;
        foreach (var n in _atOnce)
        {
            var files = Enumerable.Range(0, FilesToRead).Select(_ => paths[next++ % paths.Count]).ToArray();
            var started = Stopwatch.GetTimestamp();
            await Parallel.ForEachAsync(
                files,
                new ParallelOptions { MaxDegreeOfParallelism = n, CancellationToken = cancellationToken },
                (path, token) => new ValueTask(Task.Run(() => ReadPart(path, token), token))).ConfigureAwait(false);
            speeds[n] = FilesToRead * (double)PartSize / Stopwatch.GetElapsedTime(started).TotalSeconds;

            // Even more at once is not going to help a drive that already got slower
            if (speeds[n] < speeds[1] * 0.8)
            {
                break;
            }
        }

        return speeds;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            // The start of the server and the clients that connect to it come first
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken).ConfigureAwait(false);
            await _transcodeManager.WaitForIdleAsync(stoppingToken).ConfigureAwait(false);

            // Only one file is read at once until it is known, and holding that turn keeps the other work from getting in between
            var turns = MachineLimits.ReadTurns(1);
            await turns.WaitAsync(stoppingToken).ConfigureAwait(false);
            try
            {
                await MeasureDrivesAsync(stoppingToken).ConfigureAwait(false);
            }
            finally
            {
                turns.Release();
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The server stops
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not measure the drives, one file is read at a time");
        }
    }

    [DllImport("libc", EntryPoint = "posix_fadvise")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int Advise(SafeFileHandle file, long offset, long length, int advice);

    // What was read before comes from memory, which says nothing about the drive
    private static void Forget(string path)
    {
        const int DontNeed = 4;
        const FileOptions NoBuffering = (FileOptions)0x20000000;

        // Windows forgets a file when it is opened like this
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, OperatingSystem.IsWindows() ? NoBuffering : FileOptions.None);
        if (OperatingSystem.IsLinux())
        {
            try
            {
                _ = Advise(file.SafeFileHandle, 0, 0, DontNeed);
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
            {
                // Other places in the file are read anyway
            }
        }
    }

    private static void ReadPart(string path, CancellationToken cancellationToken)
    {
        Forget(path);
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
        file.Position = RandomNumberGenerator.GetInt32((int)((file.Length - PartSize) >> 20)) * (1L << 20);
        var buffer = new byte[1 << 20];
        for (var left = PartSize; left > 0; left -= buffer.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            file.ReadExactly(buffer);
        }
    }

    private async Task MeasureDrivesAsync(CancellationToken cancellationToken)
    {
        var mounts = DriveInfo.GetDrives().Select(d => d.RootDirectory.FullName).OrderByDescending(m => m.Length).ToArray();
        var drives = _libraryManager.GetItemList(new InternalItemsQuery
            {
                MediaTypes = [MediaType.Video],
                SourceTypes = [SourceType.Library],
                IsVirtualItem = false,
                IsFolder = false,
                Recursive = true,
                OrderBy = [(ItemSortBy.Random, SortOrder.Ascending)],
                Limit = 200
            })
            .Where(i => i.IsFileProtocol)
            .Select(i => new FileInfo(i.Path))
            .Where(f => f.Exists && f.Length > PartSize * 4L)
            .GroupBy(f => mounts.FirstOrDefault(m => f.FullName.StartsWith(m, StringComparison.Ordinal)) ?? Path.GetPathRoot(f.FullName));

        // ponytail: one limit for all drives, so the slowest decides; a limit for each when somebody has a fast and a slow one
        IReadOnlyDictionary<int, double>? slowest = null;
        foreach (var drive in drives)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_patience);
            IReadOnlyDictionary<int, double> speeds;
            try
            {
                speeds = await MeasureAsync(drive.Select(f => f.FullName).ToList(), timeout.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is OperationCanceledException or IOException or UnauthorizedAccessException)
            {
                _logger.LogInformation("Could not measure {Drive}, one file is read at a time: {Reason}", drive.Key, ex.Message);
                MachineLimits.DriveSpeeds = new Dictionary<int, double>();
                return;
            }

            var best = MachineLimits.BestFilesAtOnce(speeds);
            _logger.LogInformation(
                "{Drive} reads {Speeds}; {Best} at a time is best",
                drive.Key,
                string.Join(", ", speeds.Select(s => $"{s.Value / 1e6:F0} MB/s with {s.Key} at once")),
                best);
            if (slowest is null || best < MachineLimits.BestFilesAtOnce(slowest) || (best == MachineLimits.BestFilesAtOnce(slowest) && speeds[1] < slowest[1]))
            {
                slowest = speeds;
            }
        }

        if (slowest is not null)
        {
            MachineLimits.DriveSpeeds = slowest;
        }
    }
}
