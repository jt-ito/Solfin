using System;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace Emby.Server.Implementations.Library.Segments;

/// <summary>
/// Matches text with a regular expression an administrator typed, which can be wrong or very slow.
/// </summary>
internal static class UserPattern
{
    private static readonly ConcurrentDictionary<string, Regex?> _patterns = new(StringComparer.Ordinal);

    /// <summary>
    /// Whether some text matches a pattern.
    /// </summary>
    /// <param name="pattern">The pattern; one that is not valid matches nothing.</param>
    /// <param name="text">The text.</param>
    /// <returns>Whether it matches.</returns>
    public static bool IsMatch(string pattern, string text)
    {
        var regex = _patterns.GetOrAdd(pattern, static p =>
        {
            try
            {
                return new Regex(p, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
            }
            catch (ArgumentException)
            {
                return null;
            }
        });

        try
        {
            return regex is not null && regex.IsMatch(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }
}
