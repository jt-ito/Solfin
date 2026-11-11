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
internal sealed record EpisodeFile(Guid Id, string Path, double DurationSeconds, string Version = "");
