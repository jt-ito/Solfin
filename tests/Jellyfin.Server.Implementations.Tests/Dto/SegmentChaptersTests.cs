using System;
using System.Linq;
using Emby.Server.Implementations.Dto;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Model.MediaSegments;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Dto;

public class SegmentChaptersTests
{
    private static MediaSegmentDto Segment(MediaSegmentType type, int start, int end)
        => new() { Type = type, StartTicks = TimeSpan.FromSeconds(start).Ticks, EndTicks = TimeSpan.FromSeconds(end).Ticks };

    private static string Marks(params MediaSegmentDto[] segments)
        => string.Join(", ", SegmentChapters.From(segments, TimeSpan.FromSeconds(1420).Ticks)
            .Select(c => $"{c.Name} {TimeSpan.FromTicks(c.StartPositionTicks).TotalSeconds}"));

    [Fact]
    public void From_IntroAndCredits_MarksBothAndTheRest()
        => Assert.Equal(
            "Episode 0, Intro 72, Episode 161, Credits 1325",
            Marks(Segment(MediaSegmentType.Outro, 1325, 1420), Segment(MediaSegmentType.Intro, 72, 161)));

    [Fact]
    public void From_SegmentsAtTheStartAndTogether_AddsNoTinyChapters()
        => Assert.Equal(
            "Recap 0, Intro 30, Episode 120",
            Marks(Segment(MediaSegmentType.Recap, 2, 30), Segment(MediaSegmentType.Intro, 31, 120)));

    [Fact]
    public void From_NothingToShow_IsEmpty()
        => Assert.Equal(string.Empty, Marks(Segment(MediaSegmentType.Unknown, 10, 20)));
}
