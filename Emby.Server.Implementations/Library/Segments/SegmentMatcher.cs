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
    /// <param name="maxBits">Hashes of the same sound differ in no more bits than this; unrelated ones differ in about 16 of 32.</param>
    /// <param name="maxGap">Hashes that do not match, in a row, before a shared stretch is over.</param>
    /// <returns>Up to a few stretches in different places, the longest first; none when they share nothing.</returns>
    public static IReadOnlyList<SharedRun> FindRuns(AudioFingerprint a, AudioFingerprint b, int minLength, int maxOffset, int maxBits = 10, int maxGap = 15)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);

        var found = new List<SharedRun>();
        var hashesA = a.Hashes;
        var hashesB = b.Hashes;

        // Nearly all offsets have nothing in common, which is seen much faster by looking at many hashes at once. A stretch of
        // two blocks or more has a whole block in it, with at least this many matches (a quarter of a stretch can be different).
        // By chance there are one or two.
        const int Block = 64;
        const int BlockMatches = 16;
        var canSkip = minLength >= 2 * Block;
        var soundA = Array.ConvertAll(a.Valid, v => v ? uint.MaxValue : 0);
        var soundB = Array.ConvertAll(b.Valid, v => v ? uint.MaxValue : 0);

        for (var offset = -maxOffset; offset <= maxOffset; offset++)
        {
            // Position i of a is compared with position i + offset of b
            var from = Math.Max(0, -offset);
            var to = Math.Min(hashesA.Length, hashesB.Length - offset);
            if (to - from < minLength)
            {
                continue;
            }

            if (canSkip)
            {
                var any = false;
                for (var i = from; i + Block <= to && !any; i += Block)
                {
                    any = CountMatches(
                        hashesA.AsSpan(i, Block),
                        hashesB.AsSpan(i + offset, Block),
                        soundA.AsSpan(i, Block),
                        soundB.AsSpan(i + offset, Block),
                        (uint)maxBits) >= BlockMatches;
                }

                if (!any)
                {
                    continue;
                }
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
                    && BitOperations.PopCount(hashesA[i] ^ hashesB[i + offset]) <= maxBits;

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
                if (misses > maxGap || i == to)
                {
                    var length = last - start + 1;
                    if (length >= minLength && hits >= length * MinAudioDensity)
                    {
                        // Matches by chance carry a run a little way past where the sound really is the same
                        var trimmed = Trim(a, b, offset, start, last, maxBits);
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
    /// <param name="a">The pictures of the first episode.</param>
    /// <param name="b">The pictures of the second episode, lined up with the first.</param>
    /// <param name="perSecond">How many pictures there are for every second; one of them that looks alike is enough.</param>
    /// <returns>The first second and the length in seconds; null when no pictures look alike.</returns>
    public static (int Start, int Length)? FindLongestSameScene(IReadOnlyList<ulong> a, IReadOnlyList<ulong> b, int perSecond = 1)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);

        bool LooksAlike(int second)
        {
            for (var i = second * perSecond; i < (second + 1) * perSecond; i++)
            {
                if (BitOperations.PopCount(a[i] ^ b[i]) <= MaxVideoBitDifference)
                {
                    return true;
                }
            }

            return false;
        }

        (int Start, int Length)? best = null;
        var start = -1;
        var last = -1;
        var misses = 0;
        var count = Math.Min(a.Count, b.Count) / perSecond;
        for (var i = 0; i <= count; i++)
        {
            if (i < count && LooksAlike(i))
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

    // How many hashes, that have sound, differ in no more bits than allowed
    private static int CountMatches(ReadOnlySpan<uint> a, ReadOnlySpan<uint> b, ReadOnlySpan<uint> soundA, ReadOnlySpan<uint> soundB, uint maxBits)
    {
        var count = Vector<uint>.Zero;
        for (var i = 0; i < a.Length; i += Vector<uint>.Count)
        {
            // Counts the bits of every hash, in pairs, fours, eights and then together
            var x = new Vector<uint>(a[i..]) ^ new Vector<uint>(b[i..]);
            x -= (x >> 1) & new Vector<uint>(0x55555555);
            x = (x & new Vector<uint>(0x33333333)) + ((x >> 2) & new Vector<uint>(0x33333333));
            x = (x + (x >> 4)) & new Vector<uint>(0x0F0F0F0F);
            x += x >> 8;
            x = (x + (x >> 16)) & new Vector<uint>(0x3F);
            count -= Vector.LessThanOrEqual(x, new Vector<uint>(maxBits)) & new Vector<uint>(soundA[i..]) & new Vector<uint>(soundB[i..]);
        }

        return (int)Vector.Sum(count);
    }

    // Moves the ends of a run in until 7 of the 10 hashes next to each end match
    private static SharedRun Trim(AudioFingerprint a, AudioFingerprint b, int offset, int start, int last, int maxBits)
    {
        bool Matches(int i) => a.Valid[i]
            && b.Valid[i + offset]
            && BitOperations.PopCount(a.Hashes[i] ^ b.Hashes[i + offset]) <= maxBits;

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
