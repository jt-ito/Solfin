using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace MediaBrowser.Controller.MediaSegments;

/// <summary>
/// Tells what the detection of intros and credits looked at and decided, so that it can be checked and tuned.
/// </summary>
public interface ISegmentDetectionDiagnostics
{
    /// <summary>
    /// Gets what was kept of every season that was analyzed.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The reports, the newest first.</returns>
    Task<IReadOnlyList<SegmentDetectionReport>> GetReportsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Forgets what was found for a season and analyzes it again now.
    /// </summary>
    /// <param name="seasonId">The season.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The new report; null when the season is not known.</returns>
    Task<SegmentDetectionReport?> ReanalyzeAsync(Guid seasonId, CancellationToken cancellationToken);

    /// <summary>
    /// Forgets what was found for every season, so that the next run of the task that gets media segments analyzes them again.
    /// </summary>
    void ForgetAll();
}
