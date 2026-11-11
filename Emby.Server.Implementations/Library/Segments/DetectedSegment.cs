using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Enums;

namespace Emby.Server.Implementations.Library.Segments;

/// <summary>
/// An intro or a credits sequence that was found.
/// </summary>
/// <param name="Type">The kind of segment.</param>
/// <param name="StartSeconds">Where it starts.</param>
/// <param name="EndSeconds">Where it ends.</param>
internal sealed record DetectedSegment(MediaSegmentType Type, double StartSeconds, double EndSeconds);
