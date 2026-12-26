using System;
using System.Collections.Generic;
using System.Linq;

namespace Emby.Server.Implementations.Library.Segments;

/// <summary>
/// Finds the places the ends of a segment can move to: silences, dark pictures and the closest of some moments.
/// </summary>
internal static class SegmentEdges
{
    // Silence is looked at in steps of ten milliseconds
    private const int StepSamples = AudioFingerprint.SampleRate / 100;

    /// <summary>
    /// Finds the closest moment within some limits.
    /// </summary>
    /// <param name="moments">The moments, in seconds.</param>
    /// <param name="to">What to be close to.</param>
    /// <param name="from">The earliest it can be.</param>
    /// <param name="until">The latest it can be.</param>
    /// <returns>The moment, or <c>null</c> when there is none.</returns>
    public static double? Nearest(IEnumerable<double> moments, double to, double from, double until)
        => moments.Where(m => m >= from && m <= until).Select(m => (double?)m).MinBy(m => Math.Abs(m!.Value - to));

    /// <summary>
    /// Finds the silences in some sound.
    /// </summary>
    /// <param name="samples">The sound.</param>
    /// <param name="decibels">How loud silence can be.</param>
    /// <param name="minSeconds">How long a silence has to be.</param>
    /// <returns>The middle of every silence, in seconds from the start of the sound.</returns>
    public static IReadOnlyList<double> Silences(short[] samples, int decibels, double minSeconds)
    {
        ArgumentNullException.ThrowIfNull(samples);

        var limit = 32768 * Math.Pow(10, decibels / 20d);
        var steps = samples.Length / StepSamples;
        var found = new List<double>();
        var start = -1;
        for (var i = 0; i <= steps; i++)
        {
            var quiet = i < steps;
            for (var n = i * StepSamples; quiet && n < (i + 1) * StepSamples; n++)
            {
                quiet = Math.Abs((int)samples[n]) <= limit;
            }

            if (quiet)
            {
                start = start < 0 ? i : start;
            }
            else if (start >= 0)
            {
                if ((i - start) / 100d >= minSeconds)
                {
                    found.Add((start + i) / 200d);
                }

                start = -1;
            }
        }

        return found;
    }

    /// <summary>
    /// Finds the longest stretch of pictures that are black but for some text.
    /// </summary>
    /// <param name="darkness">How much of the picture is black in every second, in percent.</param>
    /// <param name="percent">How much has to be black.</param>
    /// <param name="min">The shortest it can be, in seconds.</param>
    /// <param name="max">The longest it can be, in seconds.</param>
    /// <returns>The first second and the length, or <c>null</c> when there is none.</returns>
    public static (int Start, int Length)? LongestDark(IReadOnlyList<double> darkness, int percent, int min, int max)
    {
        ArgumentNullException.ThrowIfNull(darkness);

        // A picture or two between the text does not end the credits
        const int MaxGap = 5;

        (int Start, int Length)? best = null;
        var start = -1;
        var last = -1;
        for (var i = 0; i <= darkness.Count + MaxGap; i++)
        {
            if (i < darkness.Count && darkness[i] >= percent)
            {
                start = start < 0 ? i : start;
                last = i;
            }
            else if (start >= 0 && i - last > MaxGap)
            {
                var length = last - start + 1;
                if (length >= min && length <= max && length > (best?.Length ?? 0))
                {
                    best = (start, length);
                }

                start = -1;
            }
        }

        return best;
    }
}
