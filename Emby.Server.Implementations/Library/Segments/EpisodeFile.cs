using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Enums;

namespace Emby.Server.Implementations.Library.Segments;

/// <summary>
/// An episode to look at.
/// </summary>
/// <param name="Id">The id of the item.</param>
/// <param name="Path">The path of the file.</param>
/// <param name="DurationSeconds">How long it is.</param>
/// <param name="Version">Changes when the file does; what was kept of it earlier is only used while it is the same.</param>
internal sealed record EpisodeFile(Guid Id, string Path, double DurationSeconds, string Version = "")
{
    /// <summary>
    /// Gets which of its sound streams is listened to, counted from 0.
    /// </summary>
    public int AudioStream { get; init; }

    /// <summary>
    /// Gets a value indicating whether segments are wanted for it, and it is not only there to compare with.
    /// </summary>
    public bool IsWanted { get; init; } = true;

    /// <summary>
    /// Gets where its chapters start, in seconds.
    /// </summary>
    public IReadOnlyList<double> Chapters { get; init; } = [];

    /// <summary>
    /// Gets where the subtitles say that a recap starts.
    /// </summary>
    public double? RecapLine { get; init; }

    /// <summary>
    /// Gets where the subtitles say that a preview starts.
    /// </summary>
    public double? PreviewLine { get; init; }
}
