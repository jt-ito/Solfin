using System;
using System.Linq;

namespace Jellyfin.Api.Helpers;

/// <summary>
/// Keeps the list of a user's private libraries, apart from the controller so it can be tested.
/// </summary>
public static class PrivateLibrariesHelper
{
    /// <summary>The most libraries one user can make private.</summary>
    public const int MaxLibraries = 20;

    /// <summary>
    /// Adds a library. Adding one that is already there changes nothing.
    /// </summary>
    /// <param name="current">The current list.</param>
    /// <param name="id">The library.</param>
    /// <returns>The new list, or null when the list is full.</returns>
    public static Guid[]? Add(Guid[] current, Guid id)
    {
        if (current.Contains(id))
        {
            return current;
        }

        return current.Length >= MaxLibraries ? null : [.. current, id];
    }

    /// <summary>
    /// Removes a library.
    /// </summary>
    /// <param name="current">The current list.</param>
    /// <param name="id">The library.</param>
    /// <returns>The remaining libraries.</returns>
    public static Guid[] Remove(Guid[] current, Guid id) => [.. current.Where(i => !i.Equals(id))];
}
