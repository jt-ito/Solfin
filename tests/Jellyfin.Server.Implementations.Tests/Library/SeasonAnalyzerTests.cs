using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Emby.Server.Implementations.Library.Segments;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.IO;
using MediaBrowser.Model.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Library;

public class SeasonAnalyzerTests
{
    private const double Duration = 900;
    private const int IntroAudio = 7001;
    private const int IntroPictures = 7002;
    private const int CreditsAudio = 8001;
    private const int CreditsPictures = 8002;

    // Where the intro starts in each episode: a cold open of a different length every time
    private static readonly double[] _introStarts = [20, 45, 30, 80, 55];

    [Fact]
    public async Task AnalyzeAsync_SharedIntroAndCredits_AreFound()
    {
        var episodes = Season(_ => { });

        var trace = new List<string>();
        var found = await AnalyzeAsync(episodes, trace);

        // What was decided can be read afterwards
        Assert.Contains(trace, line => line.Contains("ACCEPTED Intro", StringComparison.Ordinal));
        Assert.Contains(trace, line => line.Contains("ACCEPTED Outro", StringComparison.Ordinal));

        for (var i = 0; i < episodes.Count; i++)
        {
            var intro = Single(found, episodes[i], MediaSegmentType.Intro);
            Assert.InRange(intro.StartSeconds, _introStarts[i] - 1.5, _introStarts[i] + 1.5);
            Assert.InRange(intro.EndSeconds, _introStarts[i] + 58.5, _introStarts[i] + 61.5);

            var outro = Single(found, episodes[i], MediaSegmentType.Outro);
            Assert.InRange(outro.StartSeconds, Duration - 101.5, Duration - 98.5);

            // The credits go up to the end of the file, so the segment does too
            Assert.Equal(Duration, outro.EndSeconds);
        }
    }

    [Fact]
    public async Task AnalyzeAsync_CreditsMusicStartsOverTheStory_CreditsStartWhenThePicturesDo()
    {
        var episodes = Season(e =>
        {
            if (e.Seed == 4)
            {
                // The music of the credits starts 40 seconds before the pictures of the credits do
                e.Pictures.RemoveAll(r => r.Seed == CreditsPictures);
                e.Pictures.Add(new Region(Duration - 60, Duration - 5, CreditsPictures, Duration - 100));
            }
        });

        var found = await AnalyzeAsync(episodes);

        var outro = Single(found, episodes[3], MediaSegmentType.Outro);
        Assert.InRange(outro.StartSeconds, Duration - 62, Duration - 58);
        Assert.Equal(Duration, outro.EndSeconds);

        // The other episodes are not affected
        Assert.InRange(Single(found, episodes[0], MediaSegmentType.Outro).StartSeconds, Duration - 101.5, Duration - 98.5);
    }

    [Fact]
    public async Task AnalyzeAsync_SongThatIsPartOfTheEpisodeAndComesBack_IsNotTakenForTheIntro()
    {
        // A musical number the episodes all have, longer than the intro, over different pictures every time
        var episodes = Season(e => e.Audio.Add(new Region(400, 500, 5555)));

        var found = await AnalyzeAsync(episodes);

        for (var i = 0; i < episodes.Count; i++)
        {
            var intro = Single(found, episodes[i], MediaSegmentType.Intro);
            Assert.InRange(intro.StartSeconds, _introStarts[i] - 1.5, _introStarts[i] + 1.5);
        }
    }

    [Fact]
    public async Task AnalyzeAsync_SongThatComesBackAtTheEnd_IsNotTakenForTheCredits()
    {
        // A concert near the end that has the same music in every episode, but not the same pictures
        var episodes = Season(e =>
        {
            e.Audio.RemoveAll(r => r.Seed == CreditsAudio);
            e.Pictures.RemoveAll(r => r.Seed == CreditsPictures);
            e.Audio.Add(new Region(Duration - 250, Duration - 120, 6666));
        });

        var found = await AnalyzeAsync(episodes);

        foreach (var episode in episodes)
        {
            Assert.DoesNotContain(
                found.GetValueOrDefault(episode.Id) ?? [],
                s => s.Type == MediaSegmentType.Outro);
        }
    }

    [Fact]
    public async Task AnalyzeAsync_IntroAfterALongColdOpen_IsFound()
    {
        // The intro starts at about 6 minutes of a 15 minute episode, which is beyond the first 35 percent
        var episodes = Season(e =>
        {
            var start = 340 + (e.Seed * 10);
            e.Audio.RemoveAll(r => r.Seed == IntroAudio);
            e.Pictures.RemoveAll(r => r.Seed == IntroPictures);
            e.Audio.Add(new Region(start, start + 60, IntroAudio));
            e.Pictures.Add(new Region(start, start + 60, IntroPictures));
        });

        var found = await AnalyzeAsync(episodes);

        foreach (var episode in episodes)
        {
            Assert.InRange(Single(found, episode, MediaSegmentType.Intro).StartSeconds, 340 + (episode.Seed * 10) - 1.5, 340 + (episode.Seed * 10) + 1.5);
        }
    }

    [Fact]
    public async Task AnalyzeAsync_IntroChangesPartWayThroughTheSeason_BothAreFound()
    {
        // The last two episodes have another intro, which only one other episode shares
        var episodes = Season(e =>
        {
            if (e.Seed >= 4)
            {
                var start = _introStarts[e.Seed - 1];
                e.Audio.RemoveAll(r => r.Seed == IntroAudio);
                e.Pictures.RemoveAll(r => r.Seed == IntroPictures);
                e.Audio.Add(new Region(start, start + 60, IntroAudio + 100));
                e.Pictures.Add(new Region(start, start + 60, IntroPictures + 100));
            }
        });

        var found = await AnalyzeAsync(episodes);

        foreach (var episode in episodes)
        {
            Assert.InRange(Single(found, episode, MediaSegmentType.Intro).StartSeconds, _introStarts[episode.Seed - 1] - 1.5, _introStarts[episode.Seed - 1] + 1.5);
        }
    }

    [Fact]
    public async Task AnalyzeAsync_NothingInCommon_FindsNothing()
    {
        var episodes = Season(e =>
        {
            e.Audio.Clear();
            e.Pictures.Clear();
        });

        Assert.Empty(await AnalyzeAsync(episodes));
    }

    [Fact]
    public void FileFingerprintStore_KeepsAFingerprintOnlyForTheSameVersionOfTheFile()
    {
        var folder = System.IO.Path.Join(System.IO.Path.GetTempPath(), "fp-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new FileFingerprintStore(folder);
            var episode = new EpisodeFile(Guid.NewGuid(), "/a", 1400, "v1");
            var print = new AudioFingerprint([1u, 2u, uint.MaxValue], [true, false, true]);

            Assert.Null(store.Load(episode, true));
            store.Save(episode, true, print);

            var loaded = store.Load(episode, true);
            Assert.NotNull(loaded);
            Assert.Equal(print.Hashes, loaded.Hashes);
            Assert.Equal(print.Valid, loaded.Valid);
            Assert.Null(store.Load(episode, false));
            Assert.Null(store.Load(episode with { Version = "v2" }, true));
        }
        finally
        {
            if (System.IO.Directory.Exists(folder))
            {
                System.IO.Directory.Delete(folder, true);
            }
        }
    }

    [Fact]
    public async Task AnalyzeAsync_OnlyWhatTheSettingsAskForIsFound()
    {
        var episodes = Season(_ => { });

        var last = 0d;
        var found = await AnalyzeAsync(episodes, settings: new DetectionSettings { Credits = false }, progress: p => last = Math.Max(last, p));
        Assert.Equal(1, last);
        Assert.All(episodes, e => Assert.Equal(MediaSegmentType.Intro, Assert.Single(found[e.Id]).Type));

        // The intros take a minute and the credits more than a minute and a half
        found = await AnalyzeAsync(episodes, settings: new DetectionSettings { MaxIntroSeconds = 40, MaxCreditsSeconds = 60 });
        Assert.Empty(found);
    }

    [Fact]
    public async Task AnalyzeAsync_PicturesAreReadOnceForAllTheOthers()
    {
        var episodes = Season(_ => { });
        var reader = new FakeReader(episodes);

        await AnalyzeAsync(episodes, reader: reader);

        // The intro and the credits
        Assert.All(episodes, e => Assert.Equal(2, reader.PictureReads[e.Path]));
    }

    [Theory]
    [InlineData(165, true)]
    [InlineData(190, true)]
    [InlineData(400, true)]
    [InlineData(140, false)]
    public void FindRuns_StretchWithGaps_IsFoundWhereverItIs(int length, bool expected)
    {
        var random = new Random(1);
        uint[] Noise() => Enumerable.Range(0, 3000).Select(_ => (uint)random.NextInt64(1L << 32)).ToArray();
        for (var start = 1000; start < 1070; start += 7)
        {
            var (a, b) = (Noise(), Noise());
            for (var i = 0; i < length; i++)
            {
                // Some of it does not match (speech over the music), but not at the ends
                b[start + 333 + i] = i > 10 && i < length - 10 && i % 75 < 10 ? ~a[start + i] : a[start + i];
            }

            var sound = Enumerable.Repeat(true, 3000).ToArray();
            var runs = SegmentMatcher.FindRuns(new AudioFingerprint(a, sound), new AudioFingerprint(b, sound), 150, 2000);

            Assert.Equal(expected, runs.Any(r => r.Offset == 333 && Math.Abs(r.StartA - start) <= 3 && Math.Abs(r.Length - length) <= 6));
        }
    }

    [Theory]
    [InlineData(1, 1, false)]
    [InlineData(1, 1, true)]
    [InlineData(2, 3, true)]
    public async Task AnalyzeAsync_SeasonsSideBySide_StayWithinTheLimits(int files, int decoders, bool card)
    {
        var seasons = Enumerable.Range(0, 4).Select(_ => Season(_ => { }).Take(2).ToList()).ToList();
        var reader = new CountingReader(seasons.SelectMany(s => s).ToDictionary(e => e.Path + e.Id, e => e));
        using var limits = new AnalysisLimits(files, decoders, card);

        var found = await Task.WhenAll(seasons.Select(season => Task.Run(() => new SeasonAnalyzer(reader, NullLogger.Instance, limits, new DetectionSettings())
            .AnalyzeAsync(season.Select(e => new EpisodeFile(e.Id, e.Path + e.Id, Duration)).ToList(), CancellationToken.None))));

        Assert.All(found, f => Assert.Equal(2, f.Count));
        Assert.InRange(reader.MostReads, 1, files);
        Assert.InRange(reader.MostDecodes, 1, decoders + (card ? 2 : 0));
    }

    [Theory]
    [InlineData(8, 32, 4, 2, 2)]
    [InlineData(2, 32, 1, 1, 1)]
    [InlineData(1, 1, 1, 1, 1)]
    [InlineData(16, 4, 2, 2, 2)]
    [InlineData(64, 256, 8, 2, 3)]
    public void Automatic_IsWhatTheComputerCanTake(int threads, long gigabytes, int decoders, int seasons, int previews)
    {
        Assert.Equal(decoders, MachineLimits.DecodersFor(threads, gigabytes << 30));
        Assert.Equal(seasons, MachineLimits.SeasonsFor(1, decoders));
        Assert.Equal(previews, MachineLimits.PreviewsFor(threads, gigabytes << 30));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1, 100, 25, 20)] // Hard drive
    [InlineData(1, 500, 520, 510)] // Full speed already
    [InlineData(2, 100, 190, 200)]
    [InlineData(4, 500, 900, 1700)]
    [InlineData(4, 100, 110, 150)]
    public void BestFilesAtOnce_IsMoreOnlyWhenItIsFaster(int expected, params int[] speeds)
        => Assert.Equal(expected, MachineLimits.BestFilesAtOnce(speeds.Select((s, i) => (Files: 1 << i, Speed: (double)s)).ToDictionary(s => s.Files, s => s.Speed)));

    [Fact]
    public void WhatTheUserWants_ComesFirst()
    {
        var options = new IntroDetectionOptions { FilesAtOnce = 5, SeasonsAtOnce = 99, DecodersAtOnce = 12, FfmpegThreads = 7 };

        Assert.Equal((5, 8, 12, 7), (MachineLimits.FilesAtOnce(options), MachineLimits.SeasonsAtOnce(options), MachineLimits.DecodersAtOnce(options), MachineLimits.FfmpegThreads(options)));
    }

    [Fact]
    public async Task AnalyzeAsync_OneEpisode_FindsNothing()
    {
        var episodes = Season(_ => { }).Take(1).ToList();

        Assert.Empty(await AnalyzeAsync(episodes));
    }

    [Fact]
    public async Task AnalyzeAsync_BlackCreditsAndRecapLine_AreFoundInOneEpisode()
    {
        var episodes = Season(e => e.Black.Add(new Region(Duration - 90, Duration - 10, 0))).Take(1).ToList();
        episodes[0].Black.Add(new Region(50, 52, 0));
        var settings = new DetectionSettings { CreditsByBlack = true, RecapEndsAtBlack = true };

        var found = await AnalyzeAsync(episodes, settings: settings, change: e => e with { RecapLine = 3 });

        var credits = Single(found, episodes[0], MediaSegmentType.Outro);
        Assert.Equal(Duration - 90, credits.StartSeconds);
        Assert.Equal(new DetectedSegment(MediaSegmentType.Recap, 0, 50), Single(found, episodes[0], MediaSegmentType.Recap));
    }

    [Fact]
    public async Task AnalyzeAsync_OnlyTheNewEpisodeIsLookedAt()
    {
        var episodes = Season(_ => { });

        var found = await AnalyzeAsync(episodes, change: e => e with { IsWanted = e.Id.Equals(episodes[^1].Id) });

        Assert.Equal(episodes[^1].Id, Assert.Single(found).Key);
        Assert.Equal(2, found[episodes[^1].Id].Count);
    }

    [Fact]
    public async Task AnalyzeAsync_EndsMoveToChaptersAndKeyframes()
    {
        var episodes = Season(e => { });
        var plain = await AnalyzeAsync(episodes);
        var intro = Single(plain, episodes[0], MediaSegmentType.Intro);
        episodes[0].Keyframes.AddRange([intro.EndSeconds - 20, intro.EndSeconds + 1.5]);

        var found = await AnalyzeAsync(
            episodes,
            settings: new DetectionSettings { SnapToChapters = true, SnapToKeyframe = true },
            change: e => e with { Chapters = [intro.StartSeconds + 2, 9000] });

        var moved = Single(found, episodes[0], MediaSegmentType.Intro);
        Assert.Equal(intro.StartSeconds + 2, moved.StartSeconds);
        Assert.Equal(intro.EndSeconds + 1.5, moved.EndSeconds);
    }

    private static async Task<IReadOnlyDictionary<Guid, IReadOnlyList<DetectedSegment>>> AnalyzeAsync(List<FakeEpisode> episodes, List<string>? trace = null, DetectionSettings? settings = null, Action<double>? progress = null, Func<EpisodeFile, EpisodeFile>? change = null, FakeReader? reader = null)
    {
        void Collect(string line)
        {
            if (trace is not null)
            {
                lock (trace)
                {
                    trace.Add(line);
                }
            }
        }

        using var limits = new AnalysisLimits(1, 2, false);
        var analyzer = new SeasonAnalyzer(reader ?? new FakeReader(episodes), NullLogger.Instance, limits, settings ?? new DetectionSettings(), null, Collect);
        return await analyzer.AnalyzeAsync(
            episodes.Select(e => new EpisodeFile(e.Id, e.Path, Duration)).Select(change ?? (e => e)).ToList(),
            CancellationToken.None,
            progress);
    }

    private static DetectedSegment Single(IReadOnlyDictionary<Guid, IReadOnlyList<DetectedSegment>> found, FakeEpisode episode, MediaSegmentType type)
    {
        Assert.True(found.TryGetValue(episode.Id, out var segments), $"nothing found in episode {episode.Seed}");
        var ofType = segments!.Where(s => s.Type == type).ToList();
        Assert.True(ofType.Count == 1, $"{ofType.Count} segments of {type} in episode {episode.Seed}");
        return ofType[0];
    }

    // Five episodes with the same intro (shifted by a different cold open each) and the same credits
    private static List<FakeEpisode> Season(Action<FakeEpisode> change)
    {
        var episodes = new List<FakeEpisode>();
        for (var i = 0; i < _introStarts.Length; i++)
        {
            var episode = new FakeEpisode(i + 1);
            episode.Audio.Add(new Region(_introStarts[i], _introStarts[i] + 60, IntroAudio));
            episode.Pictures.Add(new Region(_introStarts[i], _introStarts[i] + 60, IntroPictures));
            episode.Audio.Add(new Region(Duration - 100, Duration - 5, CreditsAudio));
            episode.Pictures.Add(new Region(Duration - 100, Duration - 5, CreditsPictures));
            change(episode);
            episodes.Add(episode);
        }

        return episodes;
    }

    // A time span of the episode that is the same in every episode that has the region with the same seed
    private sealed record Region(double Start, double End, int Seed, double? Origin = null);

    private sealed class FakeEpisode
    {
        public FakeEpisode(int seed)
        {
            Seed = seed;
            Id = Guid.NewGuid();
            Path = "/episode" + seed;
        }

        public int Seed { get; }

        public Guid Id { get; }

        public string Path { get; }

        public List<Region> Audio { get; } = [];

        public List<Region> Pictures { get; } = [];

        public List<Region> Black { get; } = [];

        public List<double> Keyframes { get; } = [];
    }

    // Counts how much is done at the same time
    private sealed class CountingReader(Dictionary<string, FakeEpisode> episodes) : IMediaSampleReader
    {
        private readonly Dictionary<string, FakeReader> _readers = episodes.ToDictionary(e => e.Key, e => new FakeReader([e.Value]));
        private readonly Lock _lock = new();
        private int _reads;
        private int _decodes;

        public int MostReads { get; private set; }

        public int MostDecodes { get; private set; }

        public async Task<bool> WarmAsync(string path, double from, double to, CancellationToken cancellationToken)
        {
            lock (_lock)
            {
                MostReads = Math.Max(MostReads, ++_reads);
            }

            await Task.Delay(5, cancellationToken);
            lock (_lock)
            {
                _reads--;
            }

            return true;
        }

        public Task<short[]> ReadAudioAsync(string path, double startSeconds, double lengthSeconds, int stream, CancellationToken cancellationToken)
            => CountAsync(() => _readers[path].ReadAudioAsync(episodes[path].Path, startSeconds, lengthSeconds, stream, cancellationToken));

        public Task<IReadOnlyList<ulong>> ReadPicturesAsync(string path, double startSeconds, double lengthSeconds, int perSecond, CancellationToken cancellationToken)
            => CountAsync(() => _readers[path].ReadPicturesAsync(episodes[path].Path, startSeconds, lengthSeconds, perSecond, cancellationToken));

        public Task<IReadOnlyList<double>> ReadDarknessAsync(string path, double startSeconds, double lengthSeconds, int threshold, bool exact, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<double>> ReadKeyframesAsync(string path, double startSeconds, double endSeconds, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        private async Task<T> CountAsync<T>(Func<Task<T>> read)
        {
            lock (_lock)
            {
                MostDecodes = Math.Max(MostDecodes, ++_decodes);
            }

            await Task.Delay(5);
            var result = await read();
            lock (_lock)
            {
                _decodes--;
            }

            return result;
        }
    }

    private sealed class FakeReader : IMediaSampleReader
    {
        private const double NoteSeconds = 0.25;

        private readonly Dictionary<string, FakeEpisode> _episodes;

        public FakeReader(IEnumerable<FakeEpisode> episodes)
        {
            _episodes = episodes.ToDictionary(e => e.Path);
        }

        public Task<short[]> ReadAudioAsync(string path, double startSeconds, double lengthSeconds, int stream, CancellationToken cancellationToken)
        {
            var episode = _episodes[path];
            var samples = new short[(int)(lengthSeconds * AudioFingerprint.SampleRate)];
            var noise = new Random(episode.Seed);
            for (var n = 0; n < samples.Length; n++)
            {
                var t = startSeconds + ((double)n / AudioFingerprint.SampleRate);
                var region = episode.Audio.FirstOrDefault(r => t >= r.Start && t < r.End);

                // The same music in the episodes that share a region; unique music everywhere else
                var seed = region?.Seed ?? (episode.Seed * 100_000);
                var local = region is null ? t : t - region.Start;
                var note = (int)(local / NoteSeconds);
                var frequency = 300 + (Mix(seed, note) % 2400);
                var inNote = local - (note * NoteSeconds);
                var value = (6000 * Math.Sin(2 * Math.PI * frequency * inNote))
                    + (3000 * Math.Sin(2 * Math.PI * frequency * 1.25 * inNote))
                    + (noise.NextDouble() * 400);
                samples[n] = (short)value;
            }

            return Task.FromResult(samples);
        }

        public ConcurrentDictionary<string, int> PictureReads { get; } = new();

        public Task<bool> WarmAsync(string path, double from, double to, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<IReadOnlyList<ulong>> ReadPicturesAsync(string path, double startSeconds, double lengthSeconds, int perSecond, CancellationToken cancellationToken)
        {
            PictureReads.AddOrUpdate(path, 1, (_, count) => count + 1);

            var episode = _episodes[path];
            var hashes = new List<ulong>();
            for (var k = 0; k < (int)(lengthSeconds * perSecond); k++)
            {
                var t = startSeconds + ((double)k / perSecond);
                var region = episode.Pictures.FirstOrDefault(r => t >= r.Start && t < r.End);
                var seed = region?.Seed ?? (episode.Seed * 100_000);
                var index = (int)Math.Round(region is null ? t : t - (region.Origin ?? region.Start));
                hashes.Add(((ulong)Mix(seed, index) << 32) | Mix(seed + 1, index));
            }

            return Task.FromResult<IReadOnlyList<ulong>>(hashes);
        }

        public Task<IReadOnlyList<double>> ReadDarknessAsync(string path, double startSeconds, double lengthSeconds, int threshold, bool exact, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<double>>(Enumerable.Range(0, (int)lengthSeconds)
                .Select(k => exact ? k : k / 10 * 10) // Key frames every ten seconds
                .Select(k => _episodes[path].Black.Any(b => startSeconds + k >= b.Start && startSeconds + k < b.End) ? 95d : 10d)
                .ToList());

        public Task<IReadOnlyList<double>> ReadKeyframesAsync(string path, double startSeconds, double endSeconds, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<double>>(_episodes[path].Keyframes);

        private static uint Mix(int seed, int index)
        {
            unchecked
            {
                var h = (uint)seed * 2654435761u;
                h ^= (uint)index * 2246822519u;
                h ^= h >> 15;
                h *= 3266489917u;
                h ^= h >> 13;
                return h;
            }
        }
    }
}
