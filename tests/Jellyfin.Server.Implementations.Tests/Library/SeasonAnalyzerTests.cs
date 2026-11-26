using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Emby.Server.Implementations.Library.Segments;
using Jellyfin.Database.Implementations.Enums;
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
    public async Task AnalyzeAsync_OneEpisode_FindsNothing()
    {
        var episodes = Season(_ => { }).Take(1).ToList();

        Assert.Empty(await AnalyzeAsync(episodes));
    }

    private static async Task<IReadOnlyDictionary<Guid, IReadOnlyList<DetectedSegment>>> AnalyzeAsync(List<FakeEpisode> episodes, List<string>? trace = null)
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

        var analyzer = new SeasonAnalyzer(new FakeReader(episodes), NullLogger.Instance, 2, null, Collect);
        return await analyzer.AnalyzeAsync(
            episodes.Select(e => new EpisodeFile(e.Id, e.Path, Duration)).ToList(),
            CancellationToken.None);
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
    }

    private sealed class FakeReader : IMediaSampleReader
    {
        private const double NoteSeconds = 0.25;

        private readonly Dictionary<string, FakeEpisode> _episodes;

        public FakeReader(IEnumerable<FakeEpisode> episodes)
        {
            _episodes = episodes.ToDictionary(e => e.Path);
        }

        public Task<short[]> ReadAudioAsync(string path, double startSeconds, double lengthSeconds, CancellationToken cancellationToken)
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

        public Task<IReadOnlyList<ulong>> ReadPicturesAsync(string path, double startSeconds, double lengthSeconds, CancellationToken cancellationToken)
        {
            var episode = _episodes[path];
            var hashes = new List<ulong>();
            for (var k = 0; k < (int)lengthSeconds; k++)
            {
                var t = startSeconds + k;
                var region = episode.Pictures.FirstOrDefault(r => t >= r.Start && t < r.End);
                var seed = region?.Seed ?? (episode.Seed * 100_000);
                var index = (int)Math.Round(region is null ? t : t - (region.Origin ?? region.Start));
                hashes.Add(((ulong)Mix(seed, index) << 32) | Mix(seed + 1, index));
            }

            return Task.FromResult<IReadOnlyList<ulong>>(hashes);
        }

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
