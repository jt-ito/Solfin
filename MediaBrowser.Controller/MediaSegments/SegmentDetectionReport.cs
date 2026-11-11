using System;
using System.Collections.Generic;

namespace MediaBrowser.Controller.MediaSegments;

/// <summary>
/// What the detection of intros and credits did for one season.
/// </summary>
/// <param name="SeasonId">The id of the season.</param>
/// <param name="Name">The series and season it is.</param>
/// <param name="AnalyzedAt">When it was analyzed.</param>
/// <param name="Found">What was found, one line for each intro or credits sequence, with the times.</param>
/// <param name="Trace">Everything that was looked at and decided, line by line.</param>
public record SegmentDetectionReport(Guid SeasonId, string Name, DateTime AnalyzedAt, IReadOnlyList<string> Found, IReadOnlyList<string> Trace);
