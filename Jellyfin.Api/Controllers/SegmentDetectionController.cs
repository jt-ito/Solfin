using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.MediaSegments;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Api.Controllers;

/// <summary>
/// Shows what the detection of intros and credits did, and lets it be run again, so that it can be checked and tuned.
/// </summary>
[Route("Toridame/SegmentDetection")]
[Authorize(Policy = Policies.RequiresElevation)]
public class SegmentDetectionController : BaseJellyfinApiController
{
    private readonly ISegmentDetectionDiagnostics _diagnostics;

    /// <summary>
    /// Initializes a new instance of the <see cref="SegmentDetectionController"/> class.
    /// </summary>
    /// <param name="diagnostics">Instance of the <see cref="ISegmentDetectionDiagnostics"/> interface.</param>
    public SegmentDetectionController(ISegmentDetectionDiagnostics diagnostics)
    {
        _diagnostics = diagnostics;
    }

    /// <summary>
    /// Gets the reports of every season that was analyzed.
    /// </summary>
    /// <param name="format">Set to text for something to read and send on.</param>
    /// <param name="cancellationToken">Aborts the request.</param>
    /// <response code="200">Every report that is kept.</response>
    /// <returns>The reports.</returns>
    [HttpGet("Report")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetReport([FromQuery] string? format, CancellationToken cancellationToken)
    {
        var reports = await _diagnostics.GetReportsAsync(cancellationToken).ConfigureAwait(false);
        if (string.Equals(format, "text", StringComparison.OrdinalIgnoreCase))
        {
            return Text(reports);
        }

        return new OkObjectResult(reports);
    }

    /// <summary>
    /// Forgets what was found for a season and analyzes it again, which can take a few minutes.
    /// </summary>
    /// <param name="seasonId">The season. Without one, everything is forgotten and found again when the task that gets media segments next runs.</param>
    /// <param name="format">Set to text to get the report as plain text.</param>
    /// <param name="cancellationToken">Aborts the analysis.</param>
    /// <response code="200">What the analysis found.</response>
    /// <response code="404">The season was not found.</response>
    /// <returns>The new report.</returns>
    [HttpPost("Reanalyze")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Reanalyze([FromQuery] Guid? seasonId, [FromQuery] string? format, CancellationToken cancellationToken)
    {
        if (seasonId is null)
        {
            _diagnostics.ForgetAll();
            return NoContent();
        }

        var report = await _diagnostics.ReanalyzeAsync(seasonId.Value, cancellationToken).ConfigureAwait(false);
        if (report is null)
        {
            return NotFound();
        }

        if (string.Equals(format, "text", StringComparison.OrdinalIgnoreCase))
        {
            return Text([report]);
        }

        return new OkObjectResult(report);
    }

    private ContentResult Text(IReadOnlyList<SegmentDetectionReport> reports)
    {
        var text = new StringBuilder();
        foreach (var report in reports)
        {
            text.Append("=== ").Append(report.Name).Append("  (season ").Append(report.SeasonId).Append(", ").Append(report.AnalyzedAt.ToString("u", System.Globalization.CultureInfo.InvariantCulture)).AppendLine(")");
            text.AppendLine("FOUND:");
            foreach (var line in report.Found.DefaultIfEmpty("  nothing"))
            {
                text.Append("  ").AppendLine(line);
            }

            text.AppendLine("TRACE:");
            foreach (var line in report.Trace)
            {
                text.Append("  ").AppendLine(line);
            }

            text.AppendLine();
        }

        return Content(text.Length == 0 ? "Nothing was analyzed yet." : text.ToString(), "text/plain; charset=utf-8");
    }
}
