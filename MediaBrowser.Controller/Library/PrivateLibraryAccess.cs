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

    private static readonly ConcurrentDictionary<Guid, DateTime> _unlockedUntil = new();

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
