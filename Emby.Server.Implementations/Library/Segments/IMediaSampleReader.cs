using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Enums;

namespace Emby.Server.Implementations.Library.Segments;

/// <summary>
/// Reads the sound and the pictures out of a file.
/// </summary>
internal interface IMediaSampleReader
{
    /// <summary>
    /// Reads some of the sound of a file.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="startSeconds">Where to start.</param>
    /// <param name="lengthSeconds">How much to read.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Mono samples at <see cref="AudioFingerprint.SampleRate"/>; none when the file has no sound.</returns>
    Task<short[]> ReadAudioAsync(string path, double startSeconds, double lengthSeconds, CancellationToken cancellationToken);

    /// <summary>
    /// Reads one small picture hash for every second of some of the video of a file.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="startSeconds">Where to start.</param>
    /// <param name="lengthSeconds">How much to read.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The hashes; none when the video could not be read.</returns>
    Task<IReadOnlyList<ulong>> ReadPicturesAsync(string path, double startSeconds, double lengthSeconds, CancellationToken cancellationToken);
}
