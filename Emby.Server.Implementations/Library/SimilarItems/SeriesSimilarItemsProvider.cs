using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Configuration;

namespace Emby.Server.Implementations.Library.SimilarItems;

/// <summary>
/// Provides similar items for TV series using weighted genre, tag, and studio similarity.
/// </summary>
public class SeriesSimilarItemsProvider : ILocalSimilarItemsProvider<Series>
{
    private const double GenreWeight = 12.0;
    private const double TagWeight = 8.0;
    private const double StudioWeight = 6.0;
    private const double EraBonus = 2.0;

    private readonly ILibraryManager _libraryManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="SeriesSimilarItemsProvider"/> class.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    public SeriesSimilarItemsProvider(ILibraryManager libraryManager)
    {
        _libraryManager = libraryManager;
    }

    /// <inheritdoc/>
    public string Name => "Local Genre/Tag";

    /// <inheritdoc/>
    public MetadataPluginType Type => MetadataPluginType.LocalSimilarityProvider;

    /// <inheritdoc/>
    public Task<IReadOnlyList<BaseItem>> GetSimilarItemsAsync(Series item, SimilarItemsQuery query, CancellationToken cancellationToken)
    {
        var limit = query.Limit ?? 20;
        var excludeIds = new HashSet<Guid>(query.ExcludeItemIds) { item.Id };

        var internalQuery = new InternalItemsQuery(query.User)
        {
            Genres = item.Genres,
            Tags = item.Tags,
            Limit = Math.Max(300, limit * 15),
            DtoOptions = query.DtoOptions ?? new DtoOptions(),
            ExcludeItemIds = [.. excludeIds],
            IncludeItemTypes = [BaseItemKind.Series],
            EnableGroupByMetadataKey = false,
            EnableTotalRecordCount = false
        };

        var candidates = _libraryManager.GetItemList(internalQuery);
        if (candidates.Count <= 1)
        {
            return Task.FromResult(candidates);
        }

        var ranked = RankCandidates(item, candidates.OfType<Series>().ToList(), limit);
        return Task.FromResult<IReadOnlyList<BaseItem>>(ranked);
    }

    /// <summary>
    /// Ranks candidate series by weighted similarity to the source series, down-weighting
    /// overly broad umbrella genres/tags (like "Anime" or "Animation") that appear across most candidates.
    /// </summary>
    /// <param name="source">The source series.</param>
    /// <param name="candidates">The candidate series list.</param>
    /// <param name="limit">Maximum number of items to return.</param>
    /// <returns>The ranked list of similar series.</returns>
    public static IReadOnlyList<BaseItem> RankCandidates(Series source, IReadOnlyList<Series> candidates, int limit)
    {
        if (candidates.Count == 0 || limit <= 0)
        {
            return [];
        }

        var termDocFreq = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in candidates)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var g in candidate.Genres)
            {
                if (seen.Add("g:" + g))
                {
                    termDocFreq["g:" + g] = termDocFreq.GetValueOrDefault("g:" + g) + 1;
                }
            }

            foreach (var t in candidate.Tags)
            {
                if (seen.Add("t:" + t))
                {
                    termDocFreq["t:" + t] = termDocFreq.GetValueOrDefault("t:" + t) + 1;
                }
            }
        }

        var totalDocs = Math.Max(1, candidates.Count);

        return candidates
            .Where(c => !c.Id.Equals(source.Id))
            .Select(candidate => new
            {
                Item = candidate,
                Score = ScoreCandidate(source, candidate, termDocFreq, totalDocs)
            })
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.Item.CommunityRating ?? 0f)
            .ThenBy(x => x.Item.Name, StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .Select(x => (BaseItem)x.Item)
            .ToArray();
    }

    internal static double ScoreCandidate(
        Series source,
        Series candidate,
        IReadOnlyDictionary<string, int> termDocFreq,
        int totalDocs)
    {
        var sourceGenres = new HashSet<string>(source.Genres, StringComparer.OrdinalIgnoreCase);
        var sourceTags = new HashSet<string>(source.Tags, StringComparer.OrdinalIgnoreCase);
        var sourceStudios = new HashSet<string>(source.Studios, StringComparer.OrdinalIgnoreCase);

        double score = 0;

        foreach (var genre in candidate.Genres)
        {
            if (sourceGenres.Contains(genre))
            {
                var df = termDocFreq.GetValueOrDefault("g:" + genre, 1);
                var idf = Math.Log(1.0 + ((double)totalDocs / df));
                score += GenreWeight * idf;
            }
        }

        foreach (var tag in candidate.Tags)
        {
            if (sourceTags.Contains(tag))
            {
                var df = termDocFreq.GetValueOrDefault("t:" + tag, 1);
                var idf = Math.Log(1.0 + ((double)totalDocs / df));
                score += TagWeight * idf;
            }
        }

        foreach (var studio in candidate.Studios)
        {
            if (sourceStudios.Contains(studio))
            {
                score += StudioWeight;
            }
        }

        if (source.ProductionYear.HasValue
            && candidate.ProductionYear.HasValue
            && Math.Abs(source.ProductionYear.Value - candidate.ProductionYear.Value) <= 5)
        {
            score += EraBonus;
        }

        // Mildly normalize by candidate tag/genre breadth so unfocused multi-genre shows
        // don't outrank tightly matching shows.
        var breadth = Math.Sqrt(Math.Max(1, candidate.Genres.Length + (candidate.Tags.Length * 0.5)));
        return score / breadth;
    }
}
