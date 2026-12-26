using System;
using System.Linq;
using Emby.Server.Implementations.Library.Segments;
using MediaBrowser.Model.Entities;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Library;

public class ChapterSegmentsTests
{
    // Chapters as "seconds name", and what has to come out of them as "type start-end"
    [Theory]
    [InlineData("0 Intro|60 OP|150 Main EP|1330 ED|1420 PV", "Intro 60-150|Outro 1330-1420|Preview 1420-1440")]
    [InlineData("0 Episode|60 Intro|150 Episode|1330 Credits", "Intro 60-150|Outro 1330-1440")]
    [InlineData("0 Intro|90 Main EP|1330 ED", "Intro 0-90|Outro 1330-1440")]
    [InlineData("0 Intro|61 Main EP|1330 ED", "Outro 1330-1440")]
    [InlineData("0 Prologue|60 Opening|150 Episode|1330 Credits Start|1420 Credits End", "Intro 60-150|Outro 1330-1420")]
    [InlineData("0 Opening \"Seishun Complex\"|90 Part A|1330 ED & Preview", "Intro 0-90|Outro 1330-1440")]
    [InlineData("0 Opening scene|90 Operation|180 Education|270 Edge of the World|360 Post-Credits Scene", "")]
    [InlineData("0 Bilibili Intro|10 Episode|1300 End Credits", "Outro 1300-1440")]
    [InlineData("0 Episode|100 OP|900 ED", "")]
    [InlineData("0 Chapter 01|90 Chapter 02|1330 Chapter 03", "")]
    public void Find_ReadsTheNamesOfTheChapters(string chapters, string expected)
    {
        var infos = chapters.Split('|').Select(c => c.Split(' ', 2)).Select(c => new ChapterInfo
        {
            StartPositionTicks = int.Parse(c[0], System.Globalization.CultureInfo.InvariantCulture) * TimeSpan.TicksPerSecond,
            Name = c[1]
        });

        var found = ChapterSegments.Find(infos, 1440 * TimeSpan.TicksPerSecond)
            .Select(s => FormattableString.Invariant($"{s.Type} {s.StartTicks / TimeSpan.TicksPerSecond}-{s.EndTicks / TimeSpan.TicksPerSecond}"));

        Assert.Equal(expected, string.Join('|', found));
    }

    [Fact]
    public void Find_ChapterWithoutName_IsNoSegment()
        => Assert.Empty(ChapterSegments.Find([new ChapterInfo { StartPositionTicks = 0 }], TimeSpan.TicksPerMinute));
}
