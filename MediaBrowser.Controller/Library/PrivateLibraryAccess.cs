#pragma warning disable CS1591

using System;
using System.Collections.Concurrent;
using System.Linq;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Entities;

namespace MediaBrowser.Controller.Library;

/// <summary>
/// Private libraries: libraries a user hid behind their PIN. While locked they are gone everywhere for that user
/// (menus, lists, search, direct links); entering the PIN shows them again for a while.
/// The unlock lives in memory, so a restart locks everything again.
/// </summary>
public static class PrivateLibraryAccess
{
    /// <summary>
    /// How long a correct PIN keeps the private libraries visible.
    /// </summary>
    public static readonly TimeSpan UnlockDuration = TimeSpan.FromMinutes(15);

    /// <summary>
    /// How long a title someone opened while it was visible can be played on after its last use, although its library is locked again.
    /// </summary>
    public static readonly TimeSpan PlayingDuration = TimeSpan.FromHours(2);

    private static readonly ConcurrentDictionary<Guid, DateTime> _unlockedUntil = new();

    private static readonly ConcurrentDictionary<(Guid UserId, Guid ItemId), DateTime> _playingUntil = new();

    /// <summary>
    /// Gets the ids of the libraries the user made private, whether or not they are unlocked.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <returns>The library ids.</returns>
    public static Guid[] GetPrivateLibraryIds(User user)
    {
        ArgumentNullException.ThrowIfNull(user);

        // Almost every user has none; skip parsing for them, as this runs for every item that is checked.
        var stored = user.Preferences.FirstOrDefault(p => p.Kind == PreferenceKind.PrivateLibraries)?.Value;
        return string.IsNullOrEmpty(stored) ? [] : user.GetPreferenceValues<Guid>(PreferenceKind.PrivateLibraries);
    }

    /// <summary>
    /// Gets the private libraries that are hidden from the user right now: none when they are unlocked.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <returns>The library ids to hide.</returns>
    public static Guid[] GetLockedLibraryIds(User user)
    {
        var ids = GetPrivateLibraryIds(user);
        return ids.Length == 0 || IsUnlocked(user.Id, out _) ? [] : ids;
    }

    /// <summary>
    /// Gets the locked libraries together with their folders. Items are stored under those folders, not under the library.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <returns>The library and folder ids to leave out of a query.</returns>
    public static Guid[] GetLockedIdsForQuery(User user)
        => [.. GetLockedLibraryIds(user)
            .SelectMany(id => BaseItem.LibraryManager.GetItemById(id) is CollectionFolder library ? library.PhysicalFolderIds.Prepend(id) : [id])];

    /// <summary>
    /// Whether the user has unlocked their private libraries and for how long.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="until">When the unlock ends.</param>
    /// <returns>True while unlocked.</returns>
    public static bool IsUnlocked(Guid userId, out DateTime until)
    {
        if (_unlockedUntil.TryGetValue(userId, out until))
        {
            if (until > DateTime.UtcNow)
            {
                return true;
            }

            _unlockedUntil.TryRemove(userId, out _);
        }

        until = default;
        return false;
    }

    /// <summary>
    /// Shows the user's private libraries for <see cref="UnlockDuration"/>.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <returns>When the unlock ends.</returns>
    public static DateTime Unlock(Guid userId)
    {
        var until = DateTime.UtcNow + UnlockDuration;
        _unlockedUntil[userId] = until;
        return until;
    }

    /// <summary>
    /// Hides the user's private libraries again.
    /// </summary>
    /// <param name="userId">The user.</param>
    public static void Lock(Guid userId) => _unlockedUntil.TryRemove(userId, out _);

    /// <summary>
    /// Remembers that the user opened a title they are allowed to see, so that a lock does not cut it off.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="itemId">The title.</param>
    public static void StartPlaying(Guid userId, Guid itemId)
    {
        var now = DateTime.UtcNow;
        foreach (var (key, until) in _playingUntil)
        {
            if (until <= now)
            {
                _playingUntil.TryRemove(key, out _);
            }
        }

        _playingUntil[(userId, itemId)] = now + PlayingDuration;
    }

    /// <summary>
    /// Whether the user opened the title and has used it since. Counts as using it again.
    /// </summary>
    /// <param name="userId">The user, or empty for anyone.</param>
    /// <param name="itemId">The title.</param>
    /// <returns>True when it can be played on.</returns>
    public static bool KeepPlaying(Guid userId, Guid itemId)
    {
        var now = DateTime.UtcNow;
        var key = (userId, itemId);
        if (userId.Equals(default))
        {
            key = _playingUntil.FirstOrDefault(p => p.Key.ItemId.Equals(itemId) && p.Value > now).Key;
        }

        if (!_playingUntil.TryGetValue(key, out var until) || until <= now)
        {
            return false;
        }

        _playingUntil[key] = now + PlayingDuration;
        return true;
    }

    /// <summary>
    /// Whether an item is, or is inside, a private library that is locked for the user.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="item">The item.</param>
    /// <returns>True when the item must not be shown.</returns>
    public static bool IsInLockedLibrary(User user, BaseItem item)
    {
        var locked = GetLockedLibraryIds(user);
        if (locked.Length == 0)
        {
            return false;
        }

        // The ancestors include the library the item belongs to, which is not always a parent folder of it.
        return locked.Contains(item.Id) || item.GetAncestorIds().Any(locked.Contains);
    }
}
