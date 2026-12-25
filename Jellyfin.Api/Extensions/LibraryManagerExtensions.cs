using System;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Api.Extensions;

/// <summary>
/// Extensions for <see cref="ILibraryManager"/>.
/// </summary>
public static class LibraryManagerExtensions
{
    /// <summary>
    /// Gets an item the user may see, or that they are playing although its private library was locked meanwhile.
    /// </summary>
    /// <typeparam name="T">The type of item.</typeparam>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="itemId">The item.</param>
    /// <param name="userId">The user, if any.</param>
    /// <returns>The item, or null.</returns>
    public static T? GetItemToPlay<T>(this ILibraryManager libraryManager, Guid itemId, Guid? userId)
        where T : BaseItem
    {
        ArgumentNullException.ThrowIfNull(libraryManager);

        var user = userId ?? Guid.Empty;
        return libraryManager.GetItemById<T>(itemId, user)
            ?? (!user.Equals(default) && PrivateLibraryAccess.KeepPlaying(user, itemId) ? libraryManager.GetItemById<T>(itemId) : null);
    }
}
