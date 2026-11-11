using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Jellyfin.Api.Models.CustomizationDtos;

namespace Jellyfin.Api.Helpers;

/// <summary>
/// Reads the menu links an administrator typed, and keeps users' bookmarks, apart from the controllers so they can be tested.
/// Bookmarks are stored as "itemId:seconds" or "itemId:seconds:label", the label escaped so it holds no comma or colon.
/// </summary>
public static class CustomizationHelper
{
    /// <summary>The most menu links passed on.</summary>
    public const int MaxMenuLinks = 20;

    /// <summary>The most bookmarks on one item.</summary>
    public const int MaxBookmarksPerItem = 25;

    /// <summary>The most bookmarks one user can have.</summary>
    public const int MaxBookmarks = 500;

    /// <summary>The furthest position that is accepted, in seconds (about 28 hours).</summary>
    public const int MaxSeconds = 100_000;

    /// <summary>The longest label that is kept.</summary>
    public const int MaxLabelLength = 60;

    /// <summary>
    /// Reads lines like "Name | https://address | icon". Only http and https addresses are accepted; the icon is optional.
    /// </summary>
    /// <param name="text">What the administrator typed.</param>
    /// <returns>The valid links.</returns>
    public static IReadOnlyList<CustomMenuLinkDto> ParseMenuLinks(string? text)
    {
        var links = new List<CustomMenuLinkDto>();
        foreach (var line in (text ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split('|', StringSplitOptions.TrimEntries);
            if (parts.Length < 2
                || parts[0].Length == 0
                || parts[0].Length > 60
                || !Uri.TryCreate(parts[1], UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
                || !string.IsNullOrEmpty(uri.UserInfo))
            {
                continue;
            }

            var icon = parts.Length > 2 && parts[2].Length is > 0 and < 40 && parts[2].All(c => char.IsAsciiLetterOrDigit(c) || c == '_')
                ? parts[2]
                : "link";
            links.Add(new CustomMenuLinkDto { Name = parts[0], Url = uri.AbsoluteUri, Icon = icon });
            if (links.Count == MaxMenuLinks)
            {
                break;
            }
        }

        return links;
    }

    /// <summary>
    /// Reads every stored bookmark. Entries that are not understood are skipped.
    /// </summary>
    /// <param name="stored">All of the user's stored entries.</param>
    /// <returns>The bookmarks with the item they belong to.</returns>
    public static IReadOnlyList<(Guid ItemId, int Seconds, string? Label)> ParseAll(IEnumerable<string> stored)
    {
        var result = new List<(Guid, int, string?)>();
        foreach (var entry in stored)
        {
            var parts = entry.Split(':', 3);
            if (parts.Length >= 2
                && Guid.TryParseExact(parts[0], "N", out var id)
                && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var seconds))
            {
                var label = parts.Length == 3 && parts[2].Length > 0 ? Uri.UnescapeDataString(parts[2]) : null;
                result.Add((id, seconds, label));
            }
        }

        return result;
    }

    /// <summary>
    /// Gets the bookmarks of one item, earliest first.
    /// </summary>
    /// <param name="stored">All of the user's stored entries.</param>
    /// <param name="itemId">The item.</param>
    /// <returns>The bookmarks.</returns>
    public static IReadOnlyList<BookmarkDto> GetBookmarks(IEnumerable<string> stored, Guid itemId)
        => [.. ParseAll(stored)
            .Where(b => b.ItemId.Equals(itemId))
            .OrderBy(b => b.Seconds)
            .Select(b => new BookmarkDto { Seconds = b.Seconds, Label = b.Label })];

    /// <summary>
    /// Adds a bookmark, or changes the label of the one at that position. Returns null when it is out of range or a limit is reached.
    /// </summary>
    /// <param name="stored">All of the user's stored entries.</param>
    /// <param name="itemId">The item.</param>
    /// <param name="seconds">The position.</param>
    /// <param name="label">An optional label.</param>
    /// <returns>The new entries, or null.</returns>
    public static string[]? Add(IEnumerable<string> stored, Guid itemId, int seconds, string? label = null)
    {
        if (seconds is < 0 or > MaxSeconds)
        {
            return null;
        }

        var entries = stored.ToList();
        var existing = entries.FindIndex(e => IsAt(e, itemId, seconds));
        if (existing < 0 && (entries.Count >= MaxBookmarks || GetBookmarks(entries, itemId).Count >= MaxBookmarksPerItem))
        {
            return null;
        }

        var entry = Prefix(itemId) + seconds.ToString(CultureInfo.InvariantCulture) + EncodeLabel(label);
        if (existing >= 0)
        {
            entries[existing] = entry;
        }
        else
        {
            entries.Add(entry);
        }

        return [.. entries];
    }

    /// <summary>
    /// Removes a bookmark.
    /// </summary>
    /// <param name="stored">All of the user's stored entries.</param>
    /// <param name="itemId">The item.</param>
    /// <param name="seconds">The position.</param>
    /// <returns>The remaining entries.</returns>
    public static string[] Remove(IEnumerable<string> stored, Guid itemId, int seconds)
        => [.. stored.Where(e => !IsAt(e, itemId, seconds))];

    private static string Prefix(Guid itemId) => itemId.ToString("N") + ":";

    private static bool IsAt(string entry, Guid itemId, int seconds)
    {
        var start = Prefix(itemId) + seconds.ToString(CultureInfo.InvariantCulture);
        return entry == start || entry.StartsWith(start + ":", StringComparison.Ordinal);
    }

    private static string EncodeLabel(string? label)
    {
        var clean = new string((label ?? string.Empty).Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (clean.Length > MaxLabelLength)
        {
            clean = clean[..MaxLabelLength].TrimEnd();
        }

        return clean.Length == 0 ? string.Empty : ":" + Uri.EscapeDataString(clean);
    }
}
