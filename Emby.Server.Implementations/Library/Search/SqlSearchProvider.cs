#pragma warning disable RS0030 // Do not use banned APIs
#pragma warning disable CA1862 // Use the 'StringComparison' method overloads to perform case-insensitive string comparisons

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Extensions;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Configuration;
using Microsoft.EntityFrameworkCore;

namespace Emby.Server.Implementations.Library.Search;

/// <summary>
/// Built-in SQL-based search provider that queries the library database directly.
/// </summary>
public class SqlSearchProvider : IInternalSearchProvider
{
    private const int DefaultSearchLimit = 100;
    private const float ExactMatchScore = 100f;
    private const float PrefixMatchScore = 80f;
    private const float WordPrefixMatchScore = 75f;
    private const float ContainsMatchScore = 50f;
    private const float WordsMatchScore = 45f;
    private const float FuzzyMatchScore = 30f;
    private const float AliasScoreFactor = 0.95f;
    private const float FuzzyDistancePenalty = 2f;
    private const int FuzzyTriggerCount = 3;
    private const float LengthBonusMax = 0.9f;
    private const int LengthBonusReach = 200;

    private static readonly Guid _placeholderId = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private readonly IDbContextFactory<JellyfinDbContext> _dbProvider;
    private readonly IItemTypeLookup _itemTypeLookup;
    private readonly ILibraryManager _libraryManager;
    private readonly IUserManager _userManager;
    private readonly IItemQueryHelpers _queryHelpers;
    private readonly IServerConfigurationManager _configurationManager;
    private readonly SearchNameIndex _nameIndex;

    /// <summary>
    /// Initializes a new instance of the <see cref="SqlSearchProvider"/> class.
    /// </summary>
    /// <param name="dbProvider">The database context factory.</param>
    /// <param name="itemTypeLookup">The item type lookup.</param>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="userManager">The user manager.</param>
    /// <param name="queryHelpers">The shared item query helpers.</param>
    /// <param name="configurationManager">The configuration manager.</param>
    public SqlSearchProvider(
        IDbContextFactory<JellyfinDbContext> dbProvider,
        IItemTypeLookup itemTypeLookup,
        ILibraryManager libraryManager,
        IUserManager userManager,
        IItemQueryHelpers queryHelpers,
        IServerConfigurationManager configurationManager)
    {
        _dbProvider = dbProvider;
        _itemTypeLookup = itemTypeLookup;
        _libraryManager = libraryManager;
        _userManager = userManager;
        _queryHelpers = queryHelpers;
        _configurationManager = configurationManager;
        _nameIndex = new SearchNameIndex(dbProvider, _placeholderId);

        // Looking for a title with a typo in it uses the names kept in memory: they are rebuilt after the library changed.
        _libraryManager.ItemAdded += OnLibraryChanged;
        _libraryManager.ItemUpdated += OnLibraryChanged;
        _libraryManager.ItemRemoved += OnLibraryChanged;
    }

    /// <inheritdoc/>
    public string Name => "Database";

    /// <inheritdoc/>
    public MetadataPluginType Type => MetadataPluginType.SearchProvider;

    /// <inheritdoc/>
    public int Priority => 100; // Low priority - runs as fallback

    /// <summary>
    /// Makes the next search that forgives a typo read the names from the database again, even if they were read a moment ago.
    /// </summary>
    public void InvalidateNameIndex() => _nameIndex.Invalidate();

    /// <inheritdoc/>
    public bool CanSearch(SearchProviderQuery query)
    {
        // SQL search can always handle any query
        return true;
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<SearchResult>> SearchAsync(SearchProviderQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentException.ThrowIfNullOrWhiteSpace(query.SearchTerm);

        var rawSearchTerm = query.SearchTerm.Trim().RemoveDiacritics();
        if (string.IsNullOrEmpty(rawSearchTerm))
        {
            return [];
        }

        var cleanSearchTerm = rawSearchTerm.GetCleanValue();
        if (string.IsNullOrEmpty(cleanSearchTerm))
        {
            return [];
        }

        var limit = query.Limit ?? DefaultSearchLimit;
        var best = new Dictionary<Guid, float>();

        var dbContext = await _dbProvider.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            // The words as typed, as one piece of text.
            await AddPhraseMatchesAsync(dbContext, query, rawSearchTerm, 1f, limit, best, cancellationToken).ConfigureAwait(false);

            // Names the owner declared to mean the same (short names, other spellings) are looked up the same way.
            var aliases = SearchMatching.GetAliasTerms(_configurationManager.Configuration.SearchAliases, cleanSearchTerm);
            foreach (var alias in aliases)
            {
                await AddPhraseMatchesAsync(dbContext, query, alias, AliasScoreFactor, limit, best, cancellationToken).ConfigureAwait(false);
            }

            // All the words, in any order and with other words between them: "attack titan" finds "Attack on Titan".
            var words = cleanSearchTerm.Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();
            if (words.Length > 1)
            {
                await AddWordMatchesAsync(dbContext, query, words, limit, best, cancellationToken).ConfigureAwait(false);
            }

            // Little or nothing yet: forgive a typo.
            if (best.Count < FuzzyTriggerCount)
            {
                await AddFuzzyMatchesAsync(dbContext, query, cleanSearchTerm, limit, best, cancellationToken).ConfigureAwait(false);
            }
        }

        return best
            .OrderByDescending(x => x.Value)
            .ThenBy(x => x.Key)
            .Take(limit)
            .Select(x => new SearchResult(x.Key, x.Value))
            .ToArray();
    }

    // A shorter name that matches is closer to what was typed than a long one, so it ranks first among equals. The bonus
    // is less than the gap between two kinds of match, so it never lifts a result over a better kind of match.
    private static float LengthBonus(int length)
        => (1f - (Math.Min(length, LengthBonusReach) / (float)LengthBonusReach)) * LengthBonusMax;

    private static void Keep(Dictionary<Guid, float> best, Guid id, float score)
    {
        if (!best.TryGetValue(id, out var known) || score > known)
        {
            best[id] = score;
        }
    }

    private IQueryable<BaseItemEntity> Candidates(JellyfinDbContext dbContext, SearchProviderQuery query)
    {
        var dbQuery = dbContext.BaseItems
            .AsNoTracking()
            .Where(e => e.Id != _placeholderId)
            .Where(e => !e.IsVirtualItem);

        dbQuery = ApplyTypeFilter(dbQuery, query.IncludeItemTypes, query.ExcludeItemTypes);
        dbQuery = ApplyMediaTypeFilter(dbQuery, query.MediaTypes);
        dbQuery = ApplyParentFilter(dbQuery, query.ParentId);
        return ApplyUserAccessFilter(dbContext, dbQuery, query);
    }

    private async Task AddPhraseMatchesAsync(
        JellyfinDbContext dbContext,
        SearchProviderQuery query,
        string term,
        float scoreFactor,
        int limit,
        Dictionary<Guid, float> best,
        CancellationToken cancellationToken)
    {
        var cleanSearchTerm = term.GetCleanValue();
        if (string.IsNullOrEmpty(cleanSearchTerm))
        {
            return;
        }

        var cleanPrefix = cleanSearchTerm + " ";
        // OriginalTitle is stored mixed-case and isn't pre-normalized like CleanName,
        // so match it via a case-insensitive LIKE rather than a per-row case conversion
        // that may not translate to SQL on every provider.
        var likeOriginal = $"%{term}%";

        // Great benefit for users with metadata in non-latin script
        // since SortName is among other things stored transliterated.
        var sortNameShape = BaseItem.GetSortName(term, true, _configurationManager.Configuration);
        var likeSortName = string.IsNullOrWhiteSpace(sortNameShape) ? null : $"%{sortNameShape}%";

        var dbQuery = Candidates(dbContext, query);
        if (likeSortName is null)
        {
            dbQuery = dbQuery
                .Where(e => e.CleanName!.Contains(cleanSearchTerm)
                    || (e.OriginalTitle != null && EF.Functions.Like(e.OriginalTitle, likeOriginal)));
        }
        else
        {
            dbQuery = dbQuery
                .Where(e => e.CleanName!.Contains(cleanSearchTerm)
                    || (e.OriginalTitle != null && EF.Functions.Like(e.OriginalTitle, likeOriginal))
                    || (e.SortName != null && EF.Functions.Like(e.SortName, likeSortName)));
        }

        dbQuery = ExcludeVersionsOfMatchedPrimaries(dbQuery);

        // Compute the score in SQL: the ternary translates to a CASE WHEN. CleanName is
        // the pre-normalized (lowercase, diacritic-stripped) form, so we score against it
        // directly without any per-row case conversion. Items that match only via
        // OriginalTitle fall through to the Contains tier.
        // Tie-break by Id for deterministic ordering so the explicit OrderBy + Take
        // satisfies EF Core's row-limiting-with-OrderBy requirement.
        var scored = dbQuery.Select(e => new
        {
            e.Id,
            Length = e.CleanName!.Length,
            Score =
                (e.CleanName == cleanSearchTerm) ? ExactMatchScore
                : e.CleanName!.StartsWith(cleanSearchTerm) ? PrefixMatchScore
                : e.CleanName!.Contains(cleanPrefix) ? WordPrefixMatchScore
                : ContainsMatchScore
        });

        var rows = await scored
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Length)
            .ThenBy(x => x.Id)
            .Take(limit)
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var row in rows)
        {
            Keep(best, row.Id, (row.Score + LengthBonus(row.Length)) * scoreFactor);
        }
    }

    private async Task AddWordMatchesAsync(
        JellyfinDbContext dbContext,
        SearchProviderQuery query,
        string[] words,
        int limit,
        Dictionary<Guid, float> best,
        CancellationToken cancellationToken)
    {
        var dbQuery = Candidates(dbContext, query);
        foreach (var word in words)
        {
            var clean = word;
            var like = $"%{word}%";
            dbQuery = dbQuery.Where(e => e.CleanName!.Contains(clean)
                || (e.OriginalTitle != null && EF.Functions.Like(e.OriginalTitle, like)));
        }

        dbQuery = ExcludeVersionsOfMatchedPrimaries(dbQuery);

        var matches = await dbQuery
            .Select(e => new { e.Id, Length = e.CleanName!.Length })
            .OrderBy(e => e.Length)
            .ThenBy(e => e.Id)
            .Take(limit)
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var match in matches)
        {
            Keep(best, match.Id, WordsMatchScore + LengthBonus(match.Length));
        }
    }

    private async Task AddFuzzyMatchesAsync(
        JellyfinDbContext dbContext,
        SearchProviderQuery query,
        string cleanSearchTerm,
        int limit,
        Dictionary<Guid, float> best,
        CancellationToken cancellationToken)
    {
        var queryWords = SearchMatching.SplitWords(cleanSearchTerm);
        var snapshot = await _nameIndex.GetAsync(cancellationToken).ConfigureAwait(false);

        // Each typed word is compared once with every distinct word of the titles, not with every word of every title.
        var distances = queryWords.Select(word => SearchMatching.GetWordDistances(word, snapshot.Vocabulary)).ToArray();

        // Compared in memory, against the name and the original title (so a spelling of the title in another script
        // or another language is forgiven too). Which of them the user may see is settled afterwards.
        var near = new List<(Guid Id, int Distance)>();
        foreach (var entry in snapshot.Entries)
        {
            var distance = TotalDistance(distances, entry.Words);
            if (entry.OriginalWords.Length > 0)
            {
                var original = TotalDistance(distances, entry.OriginalWords);
                if (original is not null && (distance is null || original < distance))
                {
                    distance = original;
                }
            }

            if (distance is not null)
            {
                near.Add((entry.Id, distance.Value));
            }
        }

        if (near.Count == 0)
        {
            return;
        }

        var closest = near
            .OrderBy(x => x.Distance)
            .Take(limit * 3)
            .ToDictionary(x => x.Id, x => x.Distance);
        var ids = closest.Keys.ToArray();

        var visible = await ExcludeVersionsOfMatchedPrimaries(Candidates(dbContext, query).Where(e => ids.Contains(e.Id)))
            .Select(e => new { e.Id, Length = e.CleanName!.Length })
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var item in visible)
        {
            var typos = Math.Min(closest[item.Id], 9);
            Keep(best, item.Id, FuzzyMatchScore - (typos * FuzzyDistancePenalty) + LengthBonus(item.Length));
        }
    }

    // The typos it takes for every typed word to be in the title: the closest word of the title counts for each of them.
    private static int? TotalDistance(byte[][] distances, int[] titleWords)
    {
        if (titleWords.Length == 0)
        {
            return null;
        }

        var total = 0;
        foreach (var wordDistances in distances)
        {
            var best = (int)SearchMatching.NoMatch;
            foreach (var place in titleWords)
            {
                if (wordDistances[place] < best)
                {
                    best = wordDistances[place];
                }
            }

            if (best == SearchMatching.NoMatch)
            {
                return null;
            }

            total += best;
        }

        return total;
    }

    private void OnLibraryChanged(object? sender, ItemChangeEventArgs e) => _nameIndex.MarkDirty();

    private IQueryable<BaseItemEntity> ApplyTypeFilter(
        IQueryable<BaseItemEntity> query,
        BaseItemKind[] includeItemTypes,
        BaseItemKind[] excludeItemTypes)
    {
        if (includeItemTypes.Length > 0)
        {
            var includeTypeNames = MapKindsToTypeNames(includeItemTypes);
            if (includeTypeNames.Count > 0)
            {
                query = query.Where(e => includeTypeNames.Contains(e.Type));
            }
        }
        else if (excludeItemTypes.Length > 0)
        {
            var excludeTypeNames = MapKindsToTypeNames(excludeItemTypes);
            if (excludeTypeNames.Count > 0)
            {
                query = query.Where(e => !excludeTypeNames.Contains(e.Type));
            }
        }

        return query;
    }

    private static IQueryable<BaseItemEntity> ApplyMediaTypeFilter(
        IQueryable<BaseItemEntity> query,
        MediaType[] mediaTypes)
    {
        if (mediaTypes.Length == 0)
        {
            return query;
        }

        var mediaTypeNames = mediaTypes.Select(m => m.ToString()).ToArray();
        return query.Where(e => e.MediaType != null && mediaTypeNames.Contains(e.MediaType));
    }

    private static IQueryable<BaseItemEntity> ApplyParentFilter(
        IQueryable<BaseItemEntity> query,
        Guid? parentId)
    {
        if (!parentId.HasValue || parentId.Value.IsEmpty())
        {
            return query;
        }

        var pid = parentId.Value;
        return query.Where(e => e.ParentId == pid || e.Parents!.Any(p => p.ParentItemId == pid));
    }

    private static IQueryable<BaseItemEntity> ExcludeVersionsOfMatchedPrimaries(IQueryable<BaseItemEntity> query)
    {
        var matched = query;
        return query.Where(e => e.PrimaryVersionId == null || !matched.Any(p => p.Id == e.PrimaryVersionId));
    }

    private IQueryable<BaseItemEntity> ApplyUserAccessFilter(
        JellyfinDbContext dbContext,
        IQueryable<BaseItemEntity> query,
        SearchProviderQuery searchQuery)
    {
        var userId = searchQuery.UserId;
        if (!userId.HasValue || userId.Value.IsEmpty())
        {
            return query;
        }

        var user = _userManager.GetUserById(userId.Value);
        if (user is null)
        {
            return query;
        }

        var accessFilter = SearchQueryAccessFilter.Build(user, searchQuery, _libraryManager);
        return _queryHelpers.ApplyAccessFiltering(dbContext, query, accessFilter);
    }

    private List<string> MapKindsToTypeNames(BaseItemKind[] kinds)
    {
        var list = new List<string>(kinds.Length);
        foreach (var kind in kinds)
        {
            if (_itemTypeLookup.BaseItemKindNames.TryGetValue(kind, out var name) && name is not null)
            {
                list.Add(name);
            }
        }

        return list;
    }
}
