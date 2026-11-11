using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Extensions;

namespace Emby.Server.Implementations.Library.Search;

/// <summary>
/// The word-level matching used when a search does not find its text as it was typed: names the server's owner
/// declared the same (short names, other spellings) and titles that are a typo away from the query.
/// </summary>
public static class SearchMatching
{
    /// <summary>
    /// The distance that stands for "not a match" in <see cref="GetWordDistances"/>.
    /// </summary>
    public const byte NoMatch = byte.MaxValue;

    private const int MaxWordLength = 64;

    private static readonly char[] _aliasSeparators = ['=', ',', '|', ';'];

    /// <summary>
    /// Finds the other names that were declared to mean the same as the query.
    /// </summary>
    /// <param name="aliases">The alias lines, one group of names per line separated by "=" or ",".</param>
    /// <param name="cleanQuery">The query, already cleaned the way item names are.</param>
    /// <returns>The other names of every group that holds the query, cleaned; empty when there are none.</returns>
    public static IReadOnlyList<string> GetAliasTerms(string? aliases, string cleanQuery)
    {
        if (string.IsNullOrWhiteSpace(aliases) || string.IsNullOrWhiteSpace(cleanQuery))
        {
            return [];
        }

        var found = new List<string>();
        foreach (var line in aliases.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.StartsWith('#'))
            {
                continue;
            }

            var names = line.Split(_aliasSeparators, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(name => name.GetCleanValue())
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .ToArray();

            if (names.Contains(cleanQuery, StringComparer.Ordinal))
            {
                found.AddRange(names.Where(name => !string.Equals(name, cleanQuery, StringComparison.Ordinal)));
            }
        }

        return found.Distinct(StringComparer.Ordinal).ToArray();
    }

    /// <summary>
    /// Splits a cleaned name into its words.
    /// </summary>
    /// <param name="clean">The name, already cleaned the way item names are.</param>
    /// <returns>The words; none for a name that is empty.</returns>
    public static string[] SplitWords(string? clean)
        => string.IsNullOrWhiteSpace(clean) ? [] : clean.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// Checks whether every word of the query is in the title, allowing a typo in the longer words and a word that
    /// is only started.
    /// </summary>
    /// <param name="cleanQuery">The query, cleaned.</param>
    /// <param name="cleanTitle">The title, cleaned.</param>
    /// <returns><c>true</c> if the title is a plausible match for the query.</returns>
    public static bool IsFuzzyMatch(string cleanQuery, string? cleanTitle)
        => GetFuzzyDistance(SplitWords(cleanQuery), SplitWords(cleanTitle)) is not null;

    /// <summary>
    /// Works out how far a title is from a query, as the typos it would take: a word that is only started or that is
    /// in the title as it is counts for nothing, and a word with a slip in it counts for the slips.
    /// </summary>
    /// <param name="queryWords">The words of the query, cleaned.</param>
    /// <param name="titleWords">The words of the title, cleaned.</param>
    /// <returns>The distance; <c>null</c> if the title is not a plausible match (a word of the query is not in it).</returns>
    public static int? GetFuzzyDistance(string[] queryWords, string[] titleWords)
    {
        ArgumentNullException.ThrowIfNull(queryWords);
        ArgumentNullException.ThrowIfNull(titleWords);

        if (queryWords.Length == 0 || titleWords.Length == 0)
        {
            return null;
        }

        var total = 0;
        foreach (var word in queryWords)
        {
            var best = int.MaxValue;
            foreach (var titleWord in titleWords)
            {
                var distance = WordDistance(word, titleWord);
                if (distance is not null && distance < best)
                {
                    best = distance.Value;
                    if (best == 0)
                    {
                        break;
                    }
                }
            }

            if (best == int.MaxValue)
            {
                return null;
            }

            total += best;
        }

        return total;
    }

    /// <summary>
    /// Works out how far a typed word is from each word of a list, so that a search compares every distinct word once
    /// instead of every word of every title.
    /// </summary>
    /// <param name="word">The typed word, cleaned.</param>
    /// <param name="vocabulary">The distinct words of the titles, cleaned.</param>
    /// <returns>The typos for each word of the list, in the same order; <see cref="NoMatch"/> where the word is not a plausible match.</returns>
    public static byte[] GetWordDistances(string word, string[] vocabulary)
    {
        ArgumentNullException.ThrowIfNull(word);
        ArgumentNullException.ThrowIfNull(vocabulary);

        var distances = new byte[vocabulary.Length];
        for (var i = 0; i < vocabulary.Length; i++)
        {
            distances[i] = (byte)(WordDistance(word, vocabulary[i]) ?? NoMatch);
        }

        return distances;
    }

    private static int? WordDistance(string word, string titleWord)
    {
        if (titleWord.StartsWith(word, StringComparison.Ordinal))
        {
            return 0;
        }

        // One slip in a word of 4 to 7 letters, two in a longer one; short words must be exact.
        var allowed = word.Length >= 8 ? 2 : (word.Length >= 4 ? 1 : 0);
        if (allowed == 0)
        {
            return null;
        }

        // Either the whole word of the title, or the start of it as long as the word that was typed (a word that is only started)
        var start = titleWord.AsSpan(0, Math.Min(word.Length, titleWord.Length));
        var distance = Math.Min(Distance(word, start), Distance(word, titleWord));
        return distance <= allowed ? distance : null;
    }

    // The number of changes it takes to turn one word into the other: adding, leaving out or replacing a letter, or
    // swapping two letters that are next to each other ("nigth" is one change from "night"). Words that differ in
    // length by more than a couple of letters are never compared, which is most of them.
    private static int Distance(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
        if (Math.Abs(a.Length - b.Length) > 2 || a.Length > MaxWordLength || b.Length > MaxWordLength)
        {
            return int.MaxValue;
        }

        Span<int> beforePrevious = stackalloc int[b.Length + 1];
        Span<int> previous = stackalloc int[b.Length + 1];
        Span<int> current = stackalloc int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++)
        {
            previous[j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                var value = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                {
                    value = Math.Min(value, beforePrevious[j - 2] + 1);
                }

                current[j] = value;
            }

            var spare = beforePrevious;
            beforePrevious = previous;
            previous = current;
            current = spare;
        }

        return previous[b.Length];
    }
}
