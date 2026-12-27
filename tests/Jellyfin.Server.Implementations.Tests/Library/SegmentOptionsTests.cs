using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Emby.Server.Implementations.Library.Segments;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.MediaSegments;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Library;

public class SegmentOptionsTests
{
    [Fact]
    public void SavedSettingsFromBefore_UseTheGraphicsCard()
    {
        var serializer = new System.Xml.Serialization.XmlSerializer(typeof(IntroDetectionOptions));
        using var saved = new System.IO.StringReader("<IntroDetectionOptions><SeasonsAtOnce>3</SeasonsAtOnce><HardwareDecoding>false</HardwareDecoding></IntroDetectionOptions>");
        using var reader = System.Xml.XmlReader.Create(saved);

        var options = Assert.IsType<IntroDetectionOptions>(serializer.Deserialize(reader));

        Assert.True(options.UseGraphicsCard);
        Assert.Equal(3, options.SeasonsAtOnce);
    }

    private const long Second = TimeSpan.TicksPerSecond;

    [Fact]
    public void DetectionSettings_NormalOptions_AreTheDefault()
        => Assert.Equal(new DetectionSettings(), DetectionSettings.From(new IntroDetectionOptions()));

    [Fact]
    public void Chapters_FollowTheOptions()
    {
        static string Types(string name, int seconds, IntroDetectionOptions options)
            => string.Join(',', ChapterSegments.Find([new ChapterInfo { Name = "Episode" }, new ChapterInfo { Name = name, StartPositionTicks = 100 * Second }, new ChapterInfo { Name = "Rest", StartPositionTicks = (100 + seconds) * Second }], 1440 * Second, options).Select(s => s.Type));

        Assert.Equal("Intro", Types("Song", 90, new IntroDetectionOptions { IntroChapterPattern = "^song$" }));
        Assert.Equal(string.Empty, Types("Opening", 90, new IntroDetectionOptions { IntroChapterPattern = "^song$" }));
        Assert.Equal(string.Empty, Types("Opening", 90, new IntroDetectionOptions { IntroChapterPattern = "(broken" }));
        Assert.Equal(string.Empty, Types("Opening", 400, new IntroDetectionOptions()));
        Assert.Equal("Intro", Types("Opening", 400, new IntroDetectionOptions { IgnoreChapterLengths = true }));
        Assert.Equal("Commercial", Types("[SponsorBlock]: Sponsor", 40, new IntroDetectionOptions()));
        Assert.Equal(string.Empty, Types("[SponsorBlock]: Sponsor", 40, new IntroDetectionOptions { SponsorBlockChapters = false }));
        Assert.Equal("Commercial", Types("Commercial break", 40, new IntroDetectionOptions()));
    }

    [Fact]
    public void Finish_LeavesOutAndShortens()
    {
        MediaSegmentDto[] All() =>
        [
            new() { Type = MediaSegmentType.Intro, StartTicks = 0, EndTicks = 90 * Second },
            new() { Type = MediaSegmentType.Outro, StartTicks = 1300 * Second, EndTicks = 1400 * Second }
        ];
        var options = new IntroDetectionOptions { SkipFirstEpisode = true, IntroStartOffset = 5, IntroEndOffset = 3, CreditsEndOffset = 200 };

        Assert.Single(SegmentOutput.Finish(All(), new IntroDetectionOptions { FindCredits = false }, 1, 1440 * Second));
        Assert.Empty(SegmentOutput.Finish(All(), options, 1, 1440 * Second));
        var intro = Assert.Single(SegmentOutput.Finish(All(), options, 2, 1440 * Second));
        Assert.Equal((0, 87 * Second), (intro.StartTicks, intro.EndTicks));
        Assert.Contains(SegmentOutput.WithPreview(All(), new IntroDetectionOptions { PreviewAfterCredits = true }, 1440 * Second), s => s.Type == MediaSegmentType.Preview);
    }

    [Theory]
    [InlineData("/tv/Show/a.mkv", true)]
    [InlineData("/tv/Showtime/a.mkv", false)]
    public void IsExcluded_TakesWholeFolders(string path, bool expected)
        => Assert.Equal(expected, SegmentOutput.IsExcluded(new Episode { Path = path, SeriesName = "Other" }, new IntroDetectionOptions { ExcludedPaths = ["/tv/Show/"], ExcludedTitles = ["Mine"] }));

    [Fact]
    public async Task Subtitles_NameRecapsAndPreviews()
    {
        using var json = new MemoryStream(Encoding.UTF8.GetBytes("""{"TrackEvents":[{"Id":"1","Text":"<i>Previously</i>\\Non Lost","StartPositionTicks":30000000,"EndPositionTicks":50000000},{"Id":"2","Text":"Next time...","StartPositionTicks":14000000000,"EndPositionTicks":14010000000}]}"""));
        var lines = await SubtitleSegments.ParseAsync(json, CancellationToken.None);

        Assert.Equal(3, SubtitleSegments.FindRecap(lines, string.Empty, 600));
        Assert.Equal(1400, SubtitleSegments.FindPreview(lines, string.Empty, 1300));
        Assert.Null(SubtitleSegments.FindRecap(lines, "nothing", 600));
    }

    [Fact]
    public void ChooseAudio_FollowsTheLanguage()
    {
        MediaStream[] streams = [new() { Type = MediaStreamType.Video, Index = 0 }, new() { Type = MediaStreamType.Audio, Index = 1, Language = "jpn", Channels = 2 }, new() { Type = MediaStreamType.Audio, Index = 2, Language = "eng", Channels = 6 }];

        Assert.Equal(0, SubtitleSegments.ChooseAudio(streams, string.Empty, false));
        Assert.Equal(1, SubtitleSegments.ChooseAudio(streams, "eng", false));
        Assert.Equal(1, SubtitleSegments.ChooseAudio(streams, string.Empty, true));
    }

    [Fact]
    public void Silences_AreFound()
    {
        var samples = Enumerable.Repeat((short)5000, 2 * AudioFingerprint.SampleRate).ToArray();
        Array.Clear(samples, AudioFingerprint.SampleRate, AudioFingerprint.SampleRate / 2);

        Assert.Equal(1.25, Assert.Single(SegmentEdges.Silences(samples, -50, 0.33)));
        Assert.Empty(SegmentEdges.Silences(samples, -50, 0.6));
    }

    [Fact]
    public void MoveOutOfCache_KeepsWhatWasFound()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var old = Path.Join(root, "cache");
            Directory.CreateDirectory(Path.Join(old, "fingerprints"));
            File.WriteAllText(Path.Join(old, "a.json"), "1");
            File.WriteAllText(Path.Join(old, "fingerprints", "b.fp"), "2");

            var folder = IntroCreditsSegmentProvider.MoveOutOfCache(old, Path.Join(root, "data"), NullLogger.Instance);

            Assert.Equal("1", File.ReadAllText(Path.Join(folder, "a.json")));
            Assert.Equal("2", File.ReadAllText(Path.Join(folder, "fingerprints", "b.fp")));
            Assert.False(Directory.Exists(old));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void EpisodesOf_WithoutSeasonFolder_FindsThoseOfTheSeasonInOrder()
    {
        // The parent of episodes directly in the folder of the series is the series
        var season = new Season { Id = Guid.NewGuid(), SeriesId = Guid.NewGuid() };
        Episode Of(Guid seasonId, int number) => new() { Id = Guid.NewGuid(), ParentId = season.SeriesId, SeasonId = seasonId, IndexNumber = number };
        var library = new Mock<ILibraryManager>();
        library.Setup(l => l.GetItemById(season.Id)).Returns(season);
        library.Setup(l => l.GetItemList(It.IsAny<InternalItemsQuery>())).Returns([]);
        library.Setup(l => l.GetItemList(It.Is<InternalItemsQuery>(q => q.AncestorIds.Contains(season.SeriesId))))
            .Returns([Of(season.Id, 2), Of(Guid.NewGuid(), 1), Of(season.Id, 1)]);

        Assert.Equal([1, 2], IntroCreditsSegmentProvider.EpisodesOf(library.Object, season.Id).Select(e => e.IndexNumber!.Value));
    }
}
