using System;
using System.Collections.Generic;
using Emby.Server.Implementations.Library.SimilarItems;
using MediaBrowser.Controller.Entities.TV;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Library;

public class SeriesSimilarItemsProviderTests
{
    [Fact]
    public void RankCandidates_PrefersSpecificGenreOverlapOverBroadUmbrellaTag()
    {
        var akebi = new Series
        {
            Id = Guid.NewGuid(),
            Name = "Akebi's Sailor Uniform",
            Genres = ["Animation", "Anime", "Comedy", "Drama", "Slice of Life"],
            Tags = ["school", "slice of life", "coming of age"],
            Studios = ["CloverWorks"],
            ProductionYear = 2022
        };

        var bleach = new Series
        {
            Id = Guid.NewGuid(),
            Name = "Bleach",
            Genres = ["Animation", "Anime", "Action", "Adventure", "Fantasy"],
            Tags = ["shounen", "swordplay", "supernatural"],
            Studios = ["Pierrot"],
            ProductionYear = 2004
        };

        var bocchi = new Series
        {
            Id = Guid.NewGuid(),
            Name = "Bocchi the Rock!",
            Genres = ["Animation", "Anime", "Comedy", "Slice of Life"],
            Tags = ["school", "music", "slice of life"],
            Studios = ["CloverWorks"],
            ProductionYear = 2022
        };

        var skipAndLoafer = new Series
        {
            Id = Guid.NewGuid(),
            Name = "Skip and Loafer",
            Genres = ["Animation", "Anime", "Comedy", "Drama", "Slice of Life"],
            Tags = ["school", "coming of age"],
            Studios = ["P.A. Works"],
            ProductionYear = 2023
        };

        var ranked = SeriesSimilarItemsProvider.RankCandidates(akebi, [bleach, bocchi, skipAndLoafer], 3);

        Assert.Equal(3, ranked.Count);
        Assert.NotEqual(bleach.Id, ranked[0].Id);
        Assert.NotEqual(bleach.Id, ranked[1].Id);
        Assert.Equal(bleach.Id, ranked[2].Id);
    }
}
