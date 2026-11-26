using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Enums;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.Library.Segments;

/// <summary>
/// Finds the intro and the credits of the episodes of a season by looking for what the episodes have in common.
/// </summary>
/// <remarks>
/// A song that is part of an episode (a musical number, an insert song) is not in the other episodes, so it is not
/// found. A song that comes back in several episodes is only taken for an intro or for credits if the pictures that go
/// with it are the same too, so a concert at the end of an episode, or credits music playing over a scene that is not
/// over yet, is left out, or cut down to the part that really is the credits.
/// </remarks>
internal sealed class SeasonAnalyzer
{
    // An intro can follow a long cold open (some episodes have it ten minutes in), so more of the start is read than of the end
    private const double MaxStartWindowSeconds = 780;
    private const double StartWindowShare = 0.55;
    private const double MaxWindowSeconds = 600;
    private const double MaxWindowShare = 0.35;
    private const double VideoPadSeconds = 3;
    private const int MaxOffsetHashes = 7500;
    private const int MaxPartnersEachSide = 3;
    private const int MaxVideoChecks = 5;

    private static readonly SegmentRules _intro = new(MediaSegmentType.Intro, 15, 150);
    private static readonly SegmentRules _outro = new(MediaSegmentType.Outro, 20, 300);

    private readonly IMediaSampleReader _reader;
    private readonly ILogger _logger;
    private readonly int _parallelism;
    private readonly IFingerprintStore? _store;
    private readonly Action<string> _trace;

    /// <summary>
    /// Initializes a new instance of the <see cref="SeasonAnalyzer"/> class.
    /// </summary>
    /// <param name="reader">What reads the sound and the pictures of the files.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="parallelism">How many files are read at the same time.</param>
    /// <param name="store">Where the fingerprints are kept between analyses, if anywhere.</param>
    /// <param name="trace">Told everything that is looked at and decided, line by line, so that it can be checked afterwards.</param>
    public SeasonAnalyzer(IMediaSampleReader reader, ILogger logger, int parallelism, IFingerprintStore? store = null, Action<string>? trace = null)
    {
        _reader = reader;
        _logger = logger;
        _parallelism = Math.Max(1, parallelism);
        _store = store;
        _trace = trace ?? (_ => { });
    }

    /// <summary>
    /// Finds the intro and the credits of every episode of a season.
    /// </summary>
    /// <param name="episodes">The episodes of the season.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What was found, by episode; episodes without anything found are left out.</returns>
    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<DetectedSegment>>> AnalyzeAsync(
        IReadOnlyList<EpisodeFile> episodes,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(episodes);

        var found = new Dictionary<Guid, IReadOnlyList<DetectedSegment>>();
        if (episodes.Count < 2)
        {
            return found;
        }

        var intros = await FingerprintAsync(episodes, atStart: true, cancellationToken).ConfigureAwait(false);
        var outros = await FingerprintAsync(episodes, atStart: false, cancellationToken).ConfigureAwait(false);

        var introFound = await FindAsync(episodes, intros, _intro, cancellationToken).ConfigureAwait(false);
        var outroFound = await FindAsync(episodes, outros, _outro, cancellationToken).ConfigureAwait(false);

        for (var i = 0; i < episodes.Count; i++)
        {
            var segments = new List<DetectedSegment>();
            if (introFound[i] is { } intro)
            {
                segments.Add(intro);
            }

            if (outroFound[i] is { } outro && (introFound[i] is null || outro.StartSeconds >= introFound[i]!.EndSeconds))
            {
                segments.Add(outro);
            }

            if (segments.Count > 0)
            {
                found[episodes[i].Id] = segments;
            }
        }

        return found;
    }

    private static string Label(EpisodeFile episode) => System.IO.Path.GetFileName(episode.Path);

    private static string Clock(double seconds)
    {
        var span = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return FormattableString.Invariant($"{(int)span.TotalMinutes}:{span.Seconds:00}.{span.Milliseconds / 100}");
    }

    private static double WindowLength(EpisodeFile episode, bool atStart) => atStart
        ? Math.Min(MaxStartWindowSeconds, episode.DurationSeconds * StartWindowShare)
        : Math.Min(MaxWindowSeconds, episode.DurationSeconds * MaxWindowShare);

    private static double WindowStart(EpisodeFile episode, bool atStart) => atStart ? 0 : episode.DurationSeconds - WindowLength(episode, atStart);

    // The others an episode is compared with: all of them in a small season, else the ones around it
    private static List<int> PartnersOf(int index, int count)
    {
        var partners = new List<int>();
        for (var other = 0; other < count; other++)
        {
            if (other != index && (count <= (2 * MaxPartnersEachSide) + 1 || Math.Abs(other - index) <= MaxPartnersEachSide))
            {
                partners.Add(other);
            }
        }

        return partners;
    }

    private async Task<AudioFingerprint[]> FingerprintAsync(IReadOnlyList<EpisodeFile> episodes, bool atStart, CancellationToken cancellationToken)
    {
        var prints = new AudioFingerprint[episodes.Count];
        using var gate = new SemaphoreSlim(_parallelism);
        await Task.WhenAll(episodes.Select(async (episode, index) =>
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var print = _store?.Load(episode, atStart);
                var cached = print is not null;
                if (print is null)
                {
                    var samples = await _reader.ReadAudioAsync(episode.Path, WindowStart(episode, atStart), WindowLength(episode, atStart), cancellationToken).ConfigureAwait(false);
                    print = AudioFingerprint.Create(samples);
                    if (print.Hashes.Length > 0)
                    {
                        _store?.Save(episode, atStart, print);
                    }
                }

                prints[index] = print;
                var loud = print.Valid.Count(v => v);
                _trace(FormattableString.Invariant($"{Label(episode)} {(atStart ? "start" : "end")} {Clock(WindowStart(episode, atStart))}-{Clock(WindowStart(episode, atStart) + WindowLength(episode, atStart))}: {print.Hashes.Length} hashes, {loud} with sound{(cached ? ", from earlier" : string.Empty)}{(print.Hashes.Length == 0 ? "  <-- NO AUDIO WAS READ" : string.Empty)}"));
            }
            finally
            {
                gate.Release();
            }
        })).ConfigureAwait(false);

        return prints;
    }

    private async Task<DetectedSegment?[]> FindAsync(
        IReadOnlyList<EpisodeFile> episodes,
        AudioFingerprint[] prints,
        SegmentRules rules,
        CancellationToken cancellationToken)
    {
        var atStart = rules.Type == MediaSegmentType.Intro;
        var minHashes = (int)(rules.MinSeconds / AudioFingerprint.SecondsPerHash);

        // What each pair of episodes shares, worked out once for both of them
        var pairs = new Dictionary<(int, int), IReadOnlyList<SegmentMatcher.SharedRun>>();
        IEnumerable<SegmentMatcher.SharedRun> Shared(int a, int b)
        {
            var key = a < b ? (a, b) : (b, a);
            if (!pairs.TryGetValue(key, out var runs))
            {
                runs = SegmentMatcher.FindRuns(prints[key.Item1], prints[key.Item2], minHashes, MaxOffsetHashes);
                pairs[key] = runs;
            }

            // Seen from the episode asked for
            return a < b ? runs : runs.Select(r => new SegmentMatcher.SharedRun(r.StartB, r.StartA, r.Length));
        }

        var result = new DetectedSegment?[episodes.Count];
        for (var i = 0; i < episodes.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var partners = PartnersOf(i, episodes.Count);
            var runs = partners
                .SelectMany(partner => Shared(i, partner).Select(run => new SegmentMatcher.PartnerRun(partner, run)))
                .ToList();

            // The most agreed on first; one that is not the same scene in the other episodes (a song that comes back,
            // credits music over the story) does not stop the next one from being found
            // Without a majority (the intro changed part way through a season) a stretch only one other episode shares counts too,
            // but then the pictures have to confirm it
            foreach (var lenient in new[] { false, true })
            {
                var agreements = SegmentMatcher.ChooseAgreements(runs, partners.Count, lenient);
                _trace(FormattableString.Invariant($"{Label(episodes[i])} {rules.Type}: compared with {partners.Count} episodes, {runs.Count} shared stretches, {agreements.Count} that {(lenient ? "any other shares (second look)" : "most agree on")}"));
                foreach (var agreement in agreements)
                {
                    var start = WindowStart(episodes[i], atStart) + (agreement.Start * AudioFingerprint.SecondsPerHash);
                    var end = WindowStart(episodes[i], atStart) + (agreement.End * AudioFingerprint.SecondsPerHash);

                    _trace(FormattableString.Invariant($"{Label(episodes[i])} {rules.Type}: candidate {Clock(start)}-{Clock(end)} by sound, shared with {agreement.Supporters.Count} of {partners.Count}"));
                    var verified = await VerifyWithPicturesAsync(episodes, i, atStart, agreement, (start, end), rules, lenient, cancellationToken).ConfigureAwait(false);
                    if (verified is null)
                    {
                        _trace("    rejected: the pictures are not the same in the other episodes");
                        _logger.LogDebug("The {Type} found in {Path} is not the same scene in the other episodes, so it is left out", rules.Type, episodes[i].Path);
                        continue;
                    }

                    var segment = Finish(episodes[i], rules, verified.Value.Start, verified.Value.End);
                    if (segment is not null)
                    {
                        result[i] = segment;
                        _trace(FormattableString.Invariant($"    ACCEPTED {rules.Type} {Clock(segment.StartSeconds)}-{Clock(segment.EndSeconds)}"));
                        break;
                    }
                }

                if (result[i] is not null)
                {
                    break;
                }
            }

            if (result[i] is null)
            {
                _trace(FormattableString.Invariant($"{Label(episodes[i])} {rules.Type}: nothing found"));
            }
        }

        return result;
    }

    // Checks the pictures of the stretch against the other episodes that share it, and cuts it down to the part where they
    // look alike. Null when they never do.
    private async Task<(double Start, double End)?> VerifyWithPicturesAsync(
        IReadOnlyList<EpisodeFile> episodes,
        int index,
        bool atStart,
        SegmentMatcher.Agreement agreement,
        (double Start, double End) audio,
        SegmentRules rules,
        bool picturesRequired,
        CancellationToken cancellationToken)
    {
        var episode = episodes[index];
        var checkedAny = false;
        (double Start, double End)? best = null;

        foreach (var supporter in agreement.Supporters.Take(MaxVideoChecks))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var other = episodes[supporter.Partner];

            // Where the same moment is in the other episode, in seconds
            var ownStart = WindowStart(episode, atStart) + (supporter.Run.StartA * AudioFingerprint.SecondsPerHash);
            var otherStart = WindowStart(other, atStart) + (supporter.Run.StartB * AudioFingerprint.SecondsPerHash);
            var shift = otherStart - ownStart;

            var from = Math.Max(Math.Max(audio.Start - VideoPadSeconds, 0), -shift);
            var to = Math.Min(Math.Min(audio.End + VideoPadSeconds, episode.DurationSeconds), other.DurationSeconds - shift);
            var length = Math.Floor(to - from);
            if (length < rules.MinSeconds)
            {
                _trace(FormattableString.Invariant($"    vs {Label(other)}: too little of it overlaps to compare pictures"));
                continue;
            }

            var own = await _reader.ReadPicturesAsync(episode.Path, from, length, cancellationToken).ConfigureAwait(false);
            var their = await _reader.ReadPicturesAsync(other.Path, from + shift, length, cancellationToken).ConfigureAwait(false);
            if (own.Count < length / 2 || their.Count < length / 2)
            {
                // The pictures could not be read, which says nothing about the scene
                _trace(FormattableString.Invariant($"    vs {Label(other)}: pictures could not be read ({own.Count} and {their.Count} of {length})"));
                continue;
            }

            checkedAny = true;
            var scene = SegmentMatcher.FindLongestSameScene(own, their);
            if (scene is null)
            {
                _trace(FormattableString.Invariant($"    vs {Label(other)}: the pictures never look alike"));
                continue;
            }

            _trace(FormattableString.Invariant($"    vs {Label(other)}: same pictures {Clock(from + scene.Value.Start)}-{Clock(from + scene.Value.Start + scene.Value.Length)}"));

            var start = Math.Max(from + scene.Value.Start, audio.Start);
            var end = Math.Min(from + scene.Value.Start + scene.Value.Length, audio.End);

            // Close to the sound counts as the same: the pictures are only known to the second
            if (start - audio.Start < 2)
            {
                start = audio.Start;
            }

            if (audio.End - end < 2)
            {
                end = audio.End;
            }

            if (end - start >= rules.MinSeconds && (best is null || end - start > best.Value.End - best.Value.Start))
            {
                best = (start, end);
            }

            // The whole stretch looks the same, there is nothing more to learn from the others
            if (best is not null && best.Value.Start <= audio.Start && best.Value.End >= audio.End)
            {
                break;
            }
        }

        // Without any pictures to look at the sound alone has to do
        return checkedAny ? best : (picturesRequired ? null : audio);
    }

    private DetectedSegment? Finish(EpisodeFile episode, SegmentRules rules, double start, double end)
    {
        if (rules.Type == MediaSegmentType.Outro)
        {
            if (start < episode.DurationSeconds * 0.5)
            {
                return null;
            }

            // Credits that run up to the very end go to the very end
            if (episode.DurationSeconds - end < 10)
            {
                end = episode.DurationSeconds;
            }
        }
        else if (start < 2)
        {
            start = 0;
        }

        var length = end - start;
        if (length < rules.MinSeconds || length > rules.MaxSeconds)
        {
            _logger.LogDebug("Ignoring a {Type} of {Length} seconds in {Path}", rules.Type, length, episode.Path);
            _trace(FormattableString.Invariant($"    rejected: {Clock(start)}-{Clock(end)} is {length:0} seconds, outside {rules.MinSeconds}-{rules.MaxSeconds}"));
            return null;
        }

        return new DetectedSegment(rules.Type, start, end);
    }

    private sealed record SegmentRules(MediaSegmentType Type, double MinSeconds, double MaxSeconds);
}
