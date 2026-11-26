using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Emby.Server.Implementations.Library.Segments;

/// <summary>
/// Finds what two episodes have in common: music that plays in both (from the audio fingerprints) and, to make sure it is
/// the same scene and not only the same song, pictures that look alike (from the video fingerprints).
/// </summary>
internal static class SegmentMatcher
{
    // Hashes of the same sound differ in fewer bits than this; unrelated ones differ in about 16 of 32
    private const int MaxAudioBitDifference = 10;

    // Hashes that do not match, in a row, before a shared stretch is over
    private const int MaxAudioGap = 15;

    // The ends of a shared stretch are the first and last place where this many of this many hashes in a row match
    private const int TrimWindow = 10;
    private const int TrimMatches = 7;

    // How many different stretches are kept of two episodes
    private const int MaxRunsPerPair = 4;

    // How much of a shared stretch has to be matches
    private const double MinAudioDensity = 0.75;

    // Pictures of the same scene differ in fewer bits than this out of 64
    private const int MaxVideoBitDifference = 14;

    // Seconds without a matching picture before the same scene is over
    private const int MaxVideoGap = 2;

    /// <summary>
    /// Finds the longest stretches of sound that two fingerprints share.
    /// </summary>
    /// <param name="a">The first fingerprint.</param>
    /// <param name="b">The second fingerprint.</param>
    /// <param name="minLength">The shortest stretch to look for, in hashes.</param>
    /// <param name="maxOffset">How far apart, in hashes, the same sound may be in the two.</param>
    /// <returns>Up to a few stretches in different places, the longest first; none when they share nothing.</returns>
    public static IReadOnlyList<SharedRun> FindRuns(AudioFingerprint a, AudioFingerprint b, int minLength, int maxOffset)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);

        var found = new List<SharedRun>();
        var hashesA = a.Hashes;
        var hashesB = b.Hashes;

        for (var offset = -maxOffset; offset <= maxOffset; offset++)
        {
            // Position i of a is compared with position i + offset of b
            var from = Math.Max(0, -offset);
            var to = Math.Min(hashesA.Length, hashesB.Length - offset);
            if (to - from < minLength)
            {
                continue;
            }

            var start = -1;
            var last = -1;
            var hits = 0;
            var misses = 0;
            for (var i = from; i <= to; i++)
            {
                var match = i < to
                    && a.Valid[i]
                    && b.Valid[i + offset]
                    && BitOperations.PopCount(hashesA[i] ^ hashesB[i + offset]) <= MaxAudioBitDifference;

                if (match)
                {
                    if (start < 0)
                    {
                        start = i;
                        hits = 0;
                    }

                    last = i;
                    misses = 0;
                    hits++;
                    continue;
                }

                if (start < 0)
                {
                    continue;
                }

                misses++;
                if (misses > MaxAudioGap || i == to)
                {
                    var length = last - start + 1;
                    if (length >= minLength && hits >= length * MinAudioDensity)
                    {
                        // Matches by chance carry a run a little way past where the sound really is the same
                        var trimmed = Trim(a, b, offset, start, last);
                        if (trimmed.Length >= minLength)
                        {
                            found.Add(trimmed);
                        }
                    }

                    start = -1;
                }
            }
        }

        // The same sound shows up at neighbouring offsets as well; keep the longest of each place
        var kept = new List<SharedRun>();
        foreach (var run in found.OrderByDescending(r => r.Length))
        {
            if (kept.Count < MaxRunsPerPair && kept.All(k => Overlap(k, run) < 0.5))
            {
                kept.Add(run);
            }
        }

        return kept;
    }

    /// <summary>
    /// Settles which stretches of an episode most of the other episodes share, so that something seen in only one of them
    /// (a reprise of a song, a scene shown again as a recap) is not taken for the intro or the credits.
    /// </summary>
    /// <param name="runs">What the episode shares with each of the others, in hashes of the episode.</param>
    /// <param name="partners">How many other episodes it was compared with.</param>
    /// <param name="lenient">Whether a stretch one other episode shares is enough (a change of intro leaves only a few episodes with the same one).</param>
    /// <returns>The stretches with the runs that agree on them, the most agreed on first.</returns>
    public static IReadOnlyList<Agreement> ChooseAgreements(IReadOnlyList<PartnerRun> runs, int partners, bool lenient = false)
    {
        ArgumentNullException.ThrowIfNull(runs);

        var needed = lenient ? 1 : Math.Max(1, (partners + 1) / 2);
        var agreements = new List<Agreement>();
        foreach (var candidate in runs)
        {
            // Each of the others counts once, with the run of it that fits best
            var supporters = runs
                .Where(r => Overlap(candidate.Run, r.Run) >= 0.6)
                .GroupBy(r => r.Partner)
                .Select(g => g.OrderByDescending(r => r.Run.Length).First())
                .ToList();
            if (supporters.Count < needed)
            {
                continue;
            }

            var starts = supporters.Select(r => r.Run.StartA).Order().ToList();
            var ends = supporters.Select(r => r.Run.StartA + r.Run.Length).Order().ToList();
            agreements.Add(new Agreement(starts[starts.Count / 2], ends[ends.Count / 2], supporters.OrderByDescending(r => r.Run.Length).ToList()));
        }

        var kept = new List<Agreement>();
        foreach (var agreement in agreements.OrderByDescending(x => x.Supporters.Count).ThenByDescending(x => x.Length))
        {
            if (kept.All(k => Overlap(k, agreement) < 0.5))
            {
                kept.Add(agreement);
            }
        }

        return kept;
    }

    /// <summary>
    /// Finds the longest stretch in which two series of pictures look alike, one after the other.
    /// </summary>
    /// <param name="a">The pictures of the first episode, one a second.</param>
    /// <param name="b">The pictures of the second episode, lined up with the first.</param>
    /// <returns>The first second and the length in seconds; null when no pictures look alike.</returns>
    public static (int Start, int Length)? FindLongestSameScene(IReadOnlyList<ulong> a, IReadOnlyList<ulong> b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);

        (int Start, int Length)? best = null;
        var start = -1;
        var last = -1;
        var misses = 0;
        var count = Math.Min(a.Count, b.Count);
        for (var i = 0; i <= count; i++)
        {
            if (i < count && BitOperations.PopCount(a[i] ^ b[i]) <= MaxVideoBitDifference)
            {
                if (start < 0)
                {
                    start = i;
                }

                last = i;
                misses = 0;
                continue;
            }

            if (start < 0)
            {
                continue;
            }

            misses++;
            if (misses > MaxVideoGap || i == count)
            {
                var length = last - start + 1;
                if (best is null || length > best.Value.Length)
                {
                    best = (start, length);
                }

                start = -1;
            }
        }

        return best;
    }

    // Moves the ends of a run in until 7 of the 10 hashes next to each end match
    private static SharedRun Trim(AudioFingerprint a, AudioFingerprint b, int offset, int start, int last)
    {
        bool Matches(int i) => a.Valid[i]
            && b.Valid[i + offset]
            && BitOperations.PopCount(a.Hashes[i] ^ b.Hashes[i + offset]) <= MaxAudioBitDifference;

        bool Solid(int from, int step)
        {
            var count = 0;
            for (var k = 0; k < TrimWindow; k++)
            {
                var i = from + (k * step);
                if (i >= start && i <= last && Matches(i))
                {
                    count++;
                }
            }

            return count >= TrimMatches;
        }

        var first = start;
        while (first < last && !(Matches(first) && Solid(first, 1)))
        {
            first++;
        }

        var end = last;
        while (end > first && !(Matches(end) && Solid(end, -1)))
        {
            end--;
        }

        return new SharedRun(first, first + offset, end - first + 1);
    }

    private static double Overlap(Agreement x, Agreement y)
    {
        var from = Math.Max(x.Start, y.Start);
        var to = Math.Min(x.End, y.End);
        return Math.Max(0, to - from) / (double)Math.Max(1, Math.Min(x.Length, y.Length));
    }

    // How much of the shorter of two stretches lies in the other, from 0 to 1
    private static double Overlap(SharedRun x, SharedRun y)
    {
        var from = Math.Max(x.StartA, y.StartA);
        var to = Math.Min(x.StartA + x.Length, y.StartA + y.Length);
        return Math.Max(0, to - from) / (double)Math.Min(x.Length, y.Length);
    }

    /// <summary>
    /// A stretch of sound two fingerprints share. The positions are in hashes.
    /// </summary>
    /// <param name="StartA">Where it starts in the first fingerprint.</param>
    /// <param name="StartB">Where it starts in the second fingerprint.</param>
    /// <param name="Length">How long it is.</param>
    internal readonly record struct SharedRun(int StartA, int StartB, int Length)
    {
        /// <summary>
        /// Gets how far the stretch is shifted in the second fingerprint compared with the first.
        /// </summary>
        public int Offset => StartB - StartA;
    }

    /// <summary>
    /// What an episode shares with one of the others.
    /// </summary>
    /// <param name="Partner">The index of the other episode.</param>
    /// <param name="Run">The shared stretch; the first fingerprint is the episode's own.</param>
    internal readonly record struct PartnerRun(int Partner, SharedRun Run);

    /// <summary>
    /// A stretch of an episode that most of the others share.
    /// </summary>
    /// <param name="Start">Where it starts, in hashes of the episode.</param>
    /// <param name="End">Where it ends, in hashes of the episode.</param>
    /// <param name="Supporters">The others that share it, the longest match first.</param>
    internal sealed record Agreement(int Start, int End, IReadOnlyList<PartnerRun> Supporters)
    {
        /// <summary>
        /// Gets the length in hashes.
        /// </summary>
        public int Length => End - Start;
    }
}
