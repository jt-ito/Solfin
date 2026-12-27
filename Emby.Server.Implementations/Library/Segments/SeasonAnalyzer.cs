using System;
using System.Collections.Concurrent;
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
    private const double MaxWindowSeconds = 600;
    private const double MaxWindowShare = 0.35;
    private const double VideoPadSeconds = 3;
    private const int MaxOffsetHashes = 7500;
    private const int MaxPartnersEachSide = 3;
    private const int MaxVideoChecks = 5;

    // It has to be the same moment in both episodes, and one picture a second can hit a flash; decoding takes as long for more
    private const int PicturesPerSecond = 12;

    // More than asked for is read of the pictures: the others ask for nearly the same stretch
    private const double PicturesAroundSeconds = 10;

    private readonly IMediaSampleReader _reader;
    private readonly ILogger _logger;
    private readonly AnalysisLimits _limits;
    private readonly DetectionSettings _settings;
    private readonly SegmentRules _intro;
    private readonly SegmentRules _outro;
    private readonly IFingerprintStore? _store;
    private readonly Action<string> _trace;

    /// <summary>
    /// Initializes a new instance of the <see cref="SeasonAnalyzer"/> class.
    /// </summary>
    /// <param name="reader">What reads the sound and the pictures of the files.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="limits">How much is done at the same time, together with the other seasons.</param>
    /// <param name="settings">What to look for.</param>
    /// <param name="store">Where the fingerprints are kept between analyses, if anywhere.</param>
    /// <param name="trace">Told everything that is looked at and decided, line by line, so that it can be checked afterwards.</param>
    public SeasonAnalyzer(IMediaSampleReader reader, ILogger logger, AnalysisLimits limits, DetectionSettings settings, IFingerprintStore? store = null, Action<string>? trace = null)
    {
        _reader = reader;
        _logger = logger;
        _limits = limits;
        _settings = settings;
        _intro = new(MediaSegmentType.Intro, settings.MinIntroSeconds, settings.MaxIntroSeconds);
        _outro = new(MediaSegmentType.Outro, settings.MinCreditsSeconds, settings.MaxCreditsSeconds);
        _store = store;
        _trace = trace ?? (_ => { });
    }

    /// <summary>
    /// Finds the intro and the credits of every episode of a season.
    /// </summary>
    /// <param name="episodes">The episodes of the season.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="progress">Told how much is done, from 0 to 1.</param>
    /// <returns>What was found, by episode; episodes without anything found are left out.</returns>
    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<DetectedSegment>>> AnalyzeAsync(
        IReadOnlyList<EpisodeFile> episodes,
        CancellationToken cancellationToken,
        Action<double>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(episodes);

        var found = new Dictionary<Guid, IReadOnlyList<DetectedSegment>>();

        // One episode has nothing to be compared with, but can still have black credits or a recap in its subtitles
        var compareIntros = _settings.Intros && episodes.Count > 1;
        var compareCredits = _settings.Credits && episodes.Count > 1;

        // Every episode is read and then compared, for each of the two, and finished
        var steps = episodes.Count * (1 + (compareIntros ? 2 : 0) + (compareCredits ? 2 : 0));
        var stepsDone = 0;
        void Step() => progress?.Invoke((double)Interlocked.Increment(ref stepsDone) / steps);

        AudioFingerprint[]? intros;
        AudioFingerprint[]? outros;
        await _limits.Listening.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            intros = compareIntros ? await FingerprintAsync(episodes, atStart: true, Step, cancellationToken).ConfigureAwait(false) : null;
            outros = compareCredits ? await FingerprintAsync(episodes, atStart: false, Step, cancellationToken).ConfigureAwait(false) : null;
        }
        finally
        {
            _limits.Listening.Release();
        }

        var nothing = new DetectedSegment?[episodes.Count];
        var introFound = intros is null ? nothing : await FindAsync(episodes, intros, _intro, Step, cancellationToken).ConfigureAwait(false);
        var outroFound = outros is null ? nothing : await FindAsync(episodes, outros, _outro, Step, cancellationToken).ConfigureAwait(false);

        for (var i = 0; i < episodes.Count; i++)
        {
            Step();
            if (!episodes[i].IsWanted)
            {
                continue;
            }

            var segments = new List<DetectedSegment>();
            var intro = introFound[i] is null ? null : await SnapAsync(episodes[i], introFound[i]!, cancellationToken).ConfigureAwait(false);
            if (intro is not null)
            {
                segments.Add(intro);
            }

            var outro = outroFound[i] is null ? null : await SnapAsync(episodes[i], outroFound[i]!, cancellationToken).ConfigureAwait(false);
            if (outro is null && _settings.Credits && _settings.CreditsByBlack)
            {
                outro = await BlackCreditsAsync(episodes[i], cancellationToken).ConfigureAwait(false);
            }

            if (outro is not null && (intro is null || outro.StartSeconds >= intro.EndSeconds))
            {
                segments.Add(outro);
            }

            if (await RecapAsync(episodes[i], intro, cancellationToken).ConfigureAwait(false) is { } recap)
            {
                segments.Add(recap);
            }

            if (episodes[i].PreviewLine is { } line
                && episodes[i].DurationSeconds - line >= _settings.MinPreviewSeconds
                && episodes[i].DurationSeconds - line <= _settings.MaxPreviewSeconds)
            {
                segments.Add(new DetectedSegment(MediaSegmentType.Preview, line, episodes[i].DurationSeconds));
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

    private double WindowLength(EpisodeFile episode, bool atStart) => atStart
        ? Math.Min(_settings.SearchMinutes * 60, episode.DurationSeconds * _settings.SearchPercent / 100)
        : Math.Min(MaxWindowSeconds, episode.DurationSeconds * MaxWindowShare);

    private double WindowStart(EpisodeFile episode, bool atStart) => atStart ? 0 : episode.DurationSeconds - WindowLength(episode, atStart);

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

    private async Task<AudioFingerprint[]> FingerprintAsync(IReadOnlyList<EpisodeFile> episodes, bool atStart, Action step, CancellationToken cancellationToken)
    {
        var prints = new AudioFingerprint[episodes.Count];
        await Task.WhenAll(episodes.Select(async (episode, index) =>
        {
            var (start, length) = (WindowStart(episode, atStart), WindowLength(episode, atStart));
            var print = _store?.Load(episode, atStart);
            var cached = print is not null;
            if (print is null)
            {
                print = await InTurnAsync(
                    (_limits.SoundInLine, _limits.Decoders),
                    episode,
                    start,
                    length,
                    async () => AudioFingerprint.Create(await _reader.ReadAudioAsync(episode.Path, start, length, episode.AudioStream, cancellationToken).ConfigureAwait(false)),
                    cancellationToken).ConfigureAwait(false);
                if (print.Hashes.Length > 0)
                {
                    _store?.Save(episode, atStart, print);
                }
            }

            prints[index] = print;
            var loud = print.Valid.Count(v => v);
            _trace(FormattableString.Invariant($"{Label(episode)} {(atStart ? "start" : "end")} {Clock(start)}-{Clock(start + length)}: {print.Hashes.Length} hashes, {loud} with sound{(cached ? ", from earlier" : string.Empty)}{(print.Hashes.Length == 0 ? "  <-- NO AUDIO WAS READ" : string.Empty)}"));
            step();
        })).ConfigureAwait(false);

        return prints;
    }

    private async Task<DetectedSegment?[]> FindAsync(
        IReadOnlyList<EpisodeFile> episodes,
        AudioFingerprint[] prints,
        SegmentRules rules,
        Action step,
        CancellationToken cancellationToken)
    {
        var atStart = rules.Type == MediaSegmentType.Intro;
        var minHashes = (int)(rules.MinSeconds / AudioFingerprint.SecondsPerHash);

        // What each pair of episodes shares, worked out once for both of them
        var pairs = new ConcurrentDictionary<(int A, int B), IReadOnlyList<SegmentMatcher.SharedRun>>();
        await Parallel.ForEachAsync(
            Enumerable.Range(0, episodes.Count).Where(i => episodes[i].IsWanted).SelectMany(i => PartnersOf(i, episodes.Count).Select(p => (A: Math.Min(i, p), B: Math.Max(i, p)))).Distinct(),
            cancellationToken,
            async (pair, token) => pairs[pair] = await DecodeAsync(
                _limits.Decoders,
                () => Task.FromResult(SegmentMatcher.FindRuns(prints[pair.A], prints[pair.B], minHashes, MaxOffsetHashes, _settings.MaxBitDifference, (int)Math.Round(_settings.MaxGapSeconds / AudioFingerprint.SecondsPerHash))),
                token).ConfigureAwait(false)).ConfigureAwait(false);

        IEnumerable<SegmentMatcher.SharedRun> Shared(int a, int b)
        {
            var runs = pairs[(Math.Min(a, b), Math.Max(a, b))];

            // Seen from the episode asked for
            return a < b ? runs : runs.Select(r => new SegmentMatcher.SharedRun(r.StartB, r.StartA, r.Length));
        }

        var result = new DetectedSegment?[episodes.Count];
        var strips = episodes.Select(e => new PictureStrips(this, e)).ToArray();
        var lines = new List<string>[episodes.Count];
        await Task.WhenAll(Enumerable.Range(0, episodes.Count).Select(FindInAsync)).ConfigureAwait(false);
        lines.SelectMany(l => l).ToList().ForEach(_trace);
        return result;

        async Task FindInAsync(int i)
        {
            // Told afterwards, so that the episodes are not mixed up
            lines[i] = [];
            var trace = lines[i].Add;

            // Only there to compare with
            if (!episodes[i].IsWanted)
            {
                step();
                return;
            }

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
                trace(FormattableString.Invariant($"{Label(episodes[i])} {rules.Type}: compared with {partners.Count} episodes, {runs.Count} shared stretches, {agreements.Count} that {(lenient ? "any other shares (second look)" : "most agree on")}"));
                foreach (var agreement in agreements)
                {
                    var start = WindowStart(episodes[i], atStart) + (agreement.Start * AudioFingerprint.SecondsPerHash);
                    var end = WindowStart(episodes[i], atStart) + (agreement.End * AudioFingerprint.SecondsPerHash);

                    trace(FormattableString.Invariant($"{Label(episodes[i])} {rules.Type}: candidate {Clock(start)}-{Clock(end)} by sound, shared with {agreement.Supporters.Count} of {partners.Count}"));
                    var verified = await VerifyWithPicturesAsync(episodes, strips, i, atStart, agreement, (start, end), rules, lenient, trace, cancellationToken).ConfigureAwait(false);
                    if (verified is null)
                    {
                        trace("    rejected: the pictures are not the same in the other episodes");
                        _logger.LogDebug("The {Type} found in {Path} is not the same scene in the other episodes, so it is left out", rules.Type, episodes[i].Path);
                        continue;
                    }

                    var segment = Finish(episodes[i], rules, verified.Value.Start, verified.Value.End, trace);
                    if (segment is not null)
                    {
                        result[i] = segment;
                        trace(FormattableString.Invariant($"    ACCEPTED {rules.Type} {Clock(segment.StartSeconds)}-{Clock(segment.EndSeconds)}"));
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
                trace(FormattableString.Invariant($"{Label(episodes[i])} {rules.Type}: nothing found"));
            }

            step();
        }
    }

    // Checks the pictures of the stretch against the other episodes that share it, and cuts it down to the part where they
    // look alike. Null when they never do.
    private async Task<(double Start, double End)?> VerifyWithPicturesAsync(
        IReadOnlyList<EpisodeFile> episodes,
        PictureStrips[] strips,
        int index,
        bool atStart,
        SegmentMatcher.Agreement agreement,
        (double Start, double End) audio,
        SegmentRules rules,
        bool picturesRequired,
        Action<string> trace,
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
                trace(FormattableString.Invariant($"    vs {Label(other)}: too little of it overlaps to compare pictures"));
                continue;
            }

            var ownRead = strips[index].GetAsync(from, length, cancellationToken);
            var their = await strips[supporter.Partner].GetAsync(from + shift, length, cancellationToken).ConfigureAwait(false);
            var own = await ownRead.ConfigureAwait(false);
            if (own.Count < length * PicturesPerSecond / 2 || their.Count < length * PicturesPerSecond / 2)
            {
                // The pictures could not be read, which says nothing about the scene
                trace(FormattableString.Invariant($"    vs {Label(other)}: pictures could not be read ({own.Count} and {their.Count} of {length * PicturesPerSecond})"));
                continue;
            }

            checkedAny = true;
            var scene = SegmentMatcher.FindLongestSameScene(own, their, PicturesPerSecond);
            if (scene is null)
            {
                trace(FormattableString.Invariant($"    vs {Label(other)}: the pictures never look alike"));
                continue;
            }

            trace(FormattableString.Invariant($"    vs {Label(other)}: same pictures {Clock(from + scene.Value.Start)}-{Clock(from + scene.Value.Start + scene.Value.Length)}"));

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

    // The disk reads one file at a time (or as many as the settings say) into memory, from where several are decoded
    private Task<T> InTurnAsync<T>(EpisodeFile episode, double start, double length, Func<Task<T>> read, CancellationToken cancellationToken)
        => InTurnAsync((_limits.PicturesInLine, _limits.Decoders), episode, start, length, read, cancellationToken);

    private async Task<T> InTurnAsync<T>((SemaphoreSlim Line, SemaphoreSlim Decoders) limits, EpisodeFile episode, double start, double length, Func<Task<T>> read, CancellationToken cancellationToken)
    {
        await limits.Line.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _limits.Files.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (!await _reader.WarmAsync(episode.Path, start / episode.DurationSeconds, (start + length) / episode.DurationSeconds, cancellationToken).ConfigureAwait(false))
                {
                    return await DecodeAsync(limits.Decoders, read, cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                _limits.Files.Release();
            }

            return await DecodeAsync(limits.Decoders, read, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            limits.Line.Release();
        }
    }

    private static async Task<T> DecodeAsync<T>(SemaphoreSlim decoders, Func<Task<T>> decode, CancellationToken cancellationToken)
    {
        await decoders.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await decode().ConfigureAwait(false);
        }
        finally
        {
            decoders.Release();
        }
    }

    // Moves the ends of what was heard to where a cut is likely: a chapter, else a silence, and then a key frame
    private async Task<DetectedSegment> SnapAsync(EpisodeFile episode, DetectedSegment segment, CancellationToken cancellationToken)
    {
        var (start, end) = (segment.StartSeconds, segment.EndSeconds);
        var (inward, outward) = (_settings.SnapInwardSeconds, _settings.SnapOutwardSeconds);
        if (_settings.SnapToChapters && start > 0)
        {
            start = SegmentEdges.Nearest(episode.Chapters, start, start - outward, start + inward) ?? start;
        }

        if (end < episode.DurationSeconds)
        {
            var from = Math.Max(start, end - inward);
            var until = Math.Min(episode.DurationSeconds, end + outward);
            var chapter = _settings.SnapToChapters ? SegmentEdges.Nearest(episode.Chapters, end, from, until) : null;
            if (chapter is null && _settings.SnapToSilence && until > from)
            {
                var samples = await InTurnAsync(episode, from, until - from, () => _reader.ReadAudioAsync(episode.Path, from, until - from, episode.AudioStream, cancellationToken), cancellationToken).ConfigureAwait(false);
                var silences = SegmentEdges.Silences(samples, _settings.SilenceDecibels, _settings.SilenceSeconds).Select(s => from + s);
                chapter = SegmentEdges.Nearest(silences, end, from, until);
            }

            end = chapter ?? end;
            if (_settings.SnapToKeyframe && until > from)
            {
                var keyframes = await InTurnAsync(episode, from, until - from, () => _reader.ReadKeyframesAsync(episode.Path, from, until, cancellationToken), cancellationToken).ConfigureAwait(false);
                end = SegmentEdges.Nearest(keyframes, end, from, until) ?? end;
            }
        }

        if (start == segment.StartSeconds && end == segment.EndSeconds)
        {
            return segment;
        }

        _trace(FormattableString.Invariant($"{Label(episode)} {segment.Type}: moved to {Clock(start)}-{Clock(end)}"));
        return segment with { StartSeconds = start, EndSeconds = end };
    }

    private async Task<DetectedSegment?> BlackCreditsAsync(EpisodeFile episode, CancellationToken cancellationToken)
    {
        // Something can still come after the credits
        var from = Math.Floor(Math.Max(episode.DurationSeconds * 0.5, episode.DurationSeconds - _outro.MaxSeconds - 120));
        var darkness = await InTurnAsync(episode, from, episode.DurationSeconds - from, () => _reader.ReadDarknessAsync(episode.Path, from, episode.DurationSeconds - from, _settings.BlackThreshold, false, cancellationToken), cancellationToken).ConfigureAwait(false);
        var dark = SegmentEdges.LongestDark(darkness, _settings.BlackPercent, (int)_outro.MinSeconds, (int)_outro.MaxSeconds);
        _trace(FormattableString.Invariant($"{Label(episode)} Outro: {(dark is null ? "no black credits" : $"black pictures {Clock(from + dark.Value.Start)}-{Clock(from + dark.Value.Start + dark.Value.Length)}")}"));
        if (dark is null)
        {
            return null;
        }

        // The key frames only say about where it starts
        var start = from + dark.Value.Start;
        var end = start + dark.Value.Length;
        const int Around = 12;
        var near = Math.Max(0, start - Around);
        var exact = await InTurnAsync(episode, near, start - near + 1, () => _reader.ReadDarknessAsync(episode.Path, near, start - near + 1, _settings.BlackThreshold, true, cancellationToken), cancellationToken).ConfigureAwait(false);
        var lastBright = exact.ToList().FindLastIndex(d => d < _settings.BlackPercent);
        return Finish(episode, _outro, exact.Count == 0 || lastBright == exact.Count - 1 ? start : near + lastBright + 1, end, _trace);
    }

    private async Task<DetectedSegment?> RecapAsync(EpisodeFile episode, DetectedSegment? intro, CancellationToken cancellationToken)
    {
        if (episode.RecapLine is not { } line)
        {
            return null;
        }

        // It goes on until the picture turns black, or else until the intro
        var start = _settings.RecapStartsAtLine ? line : 0;
        double? end = intro is not null && intro.StartSeconds > line ? intro.StartSeconds : null;
        if (_settings.RecapEndsAtBlack)
        {
            var from = line + 1;
            var length = Math.Min(start + _settings.MaxRecapSeconds, end ?? episode.DurationSeconds) - from;
            if (length > 1)
            {
                var darkness = await InTurnAsync(episode, from, length, () => _reader.ReadDarknessAsync(episode.Path, from, length, _settings.BlackThreshold, true, cancellationToken), cancellationToken).ConfigureAwait(false);
                for (var i = 0; i < darkness.Count; i++)
                {
                    if (darkness[i] >= _settings.BlackPercent && from + i - start >= _settings.MinRecapSeconds)
                    {
                        end = from + i;
                        break;
                    }
                }
            }
        }

        var seconds = end - start;
        _trace(FormattableString.Invariant($"{Label(episode)} Recap: a line at {Clock(line)}, {(end is null ? "no end found" : $"up to {Clock(end.Value)}")}"));
        return seconds >= _settings.MinRecapSeconds && seconds <= _settings.MaxRecapSeconds
            ? new DetectedSegment(MediaSegmentType.Recap, start, end!.Value)
            : null;
    }

    private DetectedSegment? Finish(EpisodeFile episode, SegmentRules rules, double start, double end, Action<string> trace)
    {
        if (rules.Type == MediaSegmentType.Outro)
        {
            if (start < episode.DurationSeconds * 0.5)
            {
                return null;
            }

            // Credits that run up to the very end go to the very end
            if (episode.DurationSeconds - end < _settings.EndSnapSeconds)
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
            trace(FormattableString.Invariant($"    rejected: {Clock(start)}-{Clock(end)} is {length:0} seconds, outside {rules.MinSeconds}-{rules.MaxSeconds}"));
            return null;
        }

        return new DetectedSegment(rules.Type, start, end);
    }

    private sealed record SegmentRules(MediaSegmentType Type, double MinSeconds, double MaxSeconds);

    /// <summary>
    /// The pictures of an episode that were read. Nearly the same stretch is asked for by every episode it is compared with.
    /// </summary>
    private sealed class PictureStrips(SeasonAnalyzer analyzer, EpisodeFile episode)
    {
        private readonly List<(double Start, double End, Task<IReadOnlyList<ulong>> Pictures)> _strips = [];

        /// <summary>
        /// Gets the pictures of a stretch.
        /// </summary>
        /// <param name="start">Where it starts, in seconds.</param>
        /// <param name="length">The seconds to get.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The hashes; fewer when the video ends before that.</returns>
        public async Task<IReadOnlyList<ulong>> GetAsync(double start, double length, CancellationToken cancellationToken)
        {
            (double Start, double End, Task<IReadOnlyList<ulong>> Pictures) strip;
            lock (_strips)
            {
                strip = _strips.Find(s => s.Start <= start && s.End >= start + length);
                if (strip.Pictures is null)
                {
                    var from = Math.Max(0, start - PicturesAroundSeconds);
                    var to = Math.Min(Math.Max(episode.DurationSeconds, start + length), start + length + PicturesAroundSeconds);
                    strip = (from, to, analyzer.InTurnAsync((analyzer._limits.PicturesInLine, analyzer._limits.Pictures), episode, from, to - from, () => analyzer._reader.ReadPicturesAsync(episode.Path, from, to - from, PicturesPerSecond, cancellationToken), cancellationToken));
                    _strips.Add(strip);
                }
            }

            var pictures = await strip.Pictures.ConfigureAwait(false);
            return pictures
                .Skip((int)Math.Round((start - strip.Start) * PicturesPerSecond))
                .Take((int)(length * PicturesPerSecond))
                .ToList();
        }
    }
}
