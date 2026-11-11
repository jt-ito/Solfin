#pragma warning disable RS0030 // Do not use banned APIs

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations;
using Jellyfin.Extensions;
using Microsoft.EntityFrameworkCore;

namespace Emby.Server.Implementations.Library.Search;

/// <summary>
/// The words of the names of every item that can be searched, kept in memory so that looking for a title with a typo in
/// it does not mean reading all the names out of the database for each search. The index is rebuilt when the library
/// has changed, but not more often than every few seconds, as a library scan changes items all the time.
/// </summary>
internal sealed class SearchNameIndex
{
    // More names than this are not kept: it bounds the memory used on a very large library.
    private const int MaxEntries = 250_000;

    private static readonly TimeSpan _minimumAge = TimeSpan.FromSeconds(10);

    private readonly IDbContextFactory<JellyfinDbContext> _dbProvider;
    private readonly Guid _placeholderId;
    private readonly Lock _gate = new();

    private Snapshot _snapshot = new([], []);
    private DateTime _builtAt = DateTime.MinValue;
    private bool _dirty = true;
    private Task<Snapshot>? _building;

    /// <summary>
    /// Initializes a new instance of the <see cref="SearchNameIndex"/> class.
    /// </summary>
    /// <param name="dbProvider">The database context factory.</param>
    /// <param name="placeholderId">The id of the placeholder item, which is never a result.</param>
    public SearchNameIndex(IDbContextFactory<JellyfinDbContext> dbProvider, Guid placeholderId)
    {
        _dbProvider = dbProvider;
        _placeholderId = placeholderId;
    }

    /// <summary>
    /// Notes that the library changed. The index is rebuilt the next time it is used, once it is a few seconds old.
    /// </summary>
    public void MarkDirty()
    {
        lock (_gate)
        {
            _dirty = true;
        }
    }

    /// <summary>
    /// Notes that the library changed and that the index has to be rebuilt the next time it is used, however new it is.
    /// </summary>
    public void Invalidate()
    {
        lock (_gate)
        {
            _dirty = true;
            _builtAt = DateTime.MinValue;
        }
    }

    /// <summary>
    /// Gets the names, building the index first when it has never been built or the library changed since.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The names; the same snapshot is handed to every caller, so it must not be changed.</returns>
    public Task<Snapshot> GetAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!NeedsBuild())
            {
                return Task.FromResult(_snapshot);
            }

            // Searches at the same time share the one build; one of them going away does not stop it.
            var building = _building ??= BuildAsync();
            if (building.IsCompleted)
            {
                // It finished before it could be kept (the build clears it when it ends)
                _building = null;
            }

            return building.WaitAsync(cancellationToken);
        }
    }

    private bool NeedsBuild() => _builtAt == DateTime.MinValue || (_dirty && DateTime.UtcNow - _builtAt >= _minimumAge);

    private async Task<Snapshot> BuildAsync()
    {
        try
        {
            lock (_gate)
            {
                // A change that comes in while this is reading counts for the next build.
                _dirty = false;
            }

            var dbContext = await _dbProvider.CreateDbContextAsync(CancellationToken.None).ConfigureAwait(false);
            await using (dbContext.ConfigureAwait(false))
            {
                var rows = await dbContext.BaseItems
                    .AsNoTracking()
                    .Where(e => e.Id != _placeholderId && !e.IsVirtualItem && e.CleanName != null)
                    .Select(e => new { e.Id, e.CleanName, e.OriginalTitle })
                    .Take(MaxEntries)
                    .ToArrayAsync(CancellationToken.None)
                    .ConfigureAwait(false);

                var places = new Dictionary<string, int>(StringComparer.Ordinal);
                var vocabulary = new List<string>();

                int[] Places(string[] words)
                {
                    var ids = new int[words.Length];
                    for (var i = 0; i < words.Length; i++)
                    {
                        if (!places.TryGetValue(words[i], out var place))
                        {
                            place = vocabulary.Count;
                            places[words[i]] = place;
                            vocabulary.Add(words[i]);
                        }

                        ids[i] = place;
                    }

                    return ids;
                }

                var entries = rows
                    .Select(row => new Entry(
                        row.Id,
                        Places(SearchMatching.SplitWords(row.CleanName)),
                        Places(SearchMatching.SplitWords(row.OriginalTitle?.GetCleanValue()))))
                    .ToArray();
                var snapshot = new Snapshot(entries, vocabulary.ToArray());

                lock (_gate)
                {
                    _snapshot = snapshot;
                    _builtAt = DateTime.UtcNow;
                }

                return snapshot;
            }
        }
        finally
        {
            lock (_gate)
            {
                _building = null;
            }
        }
    }

    /// <summary>
    /// The words of the name and of the original title of an item, as places in the vocabulary.
    /// </summary>
    /// <param name="Id">The id of the item.</param>
    /// <param name="Words">The words of the name.</param>
    /// <param name="OriginalWords">The words of the original title; none without one.</param>
    internal readonly record struct Entry(Guid Id, int[] Words, int[] OriginalWords);

    /// <summary>
    /// Everything that was read: the items, and the distinct words they are made of.
    /// </summary>
    /// <param name="Entries">The items.</param>
    /// <param name="Vocabulary">The distinct words; the words of the items are places in this list.</param>
    internal sealed record Snapshot(Entry[] Entries, string[] Vocabulary);
}
