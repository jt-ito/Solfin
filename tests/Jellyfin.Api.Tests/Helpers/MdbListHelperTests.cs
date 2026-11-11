using System.Linq;
using Jellyfin.Api.Helpers;
using Xunit;

namespace Jellyfin.Api.Tests.Helpers;

public class MdbListHelperTests
{
    [Theory]
    [InlineData(false, "tt0111161", "278", "imdb/movie/tt0111161/")]
    [InlineData(true, "tt0903747", null, "imdb/show/tt0903747/")]
    [InlineData(false, null, "278", "tmdb/movie/278/")]
    [InlineData(true, "", "1396", "tmdb/show/1396/")]
    [InlineData(false, "nm123", null, null)]
    [InlineData(false, "tt1/../x", null, null)]
    [InlineData(false, null, "12a", null)]
    [InlineData(false, null, null, null)]
    public void BuildPath_OnlyAcceptsSafeIds(bool series, string? imdb, string? tmdb, string? expected)
        => Assert.Equal(expected, MdbListHelper.BuildPath(series, imdb, tmdb));

    [Fact]
    public void ParseRatings_KeepsKnownSourcesWithAValue()
    {
        const string Json = """
            {"title":"x","ratings":[
              {"source":"imdb","value":9.3,"score":93,"votes":3000000},
              {"source":"Letterboxd","value":4.6,"score":92,"votes":null},
              {"source":"tomatoes","value":null,"score":null},
              {"source":"somethingnew","value":1,"score":1},
              {"source":"imdb","value":1,"score":1},
              {"value":3}
            ]}
            """;

        var ratings = MdbListHelper.ParseRatings(Json);

        Assert.Equal(new[] { "imdb", "letterboxd" }, ratings.Select(r => r.Source));
        Assert.Equal(9.3, ratings[0].Value);
        Assert.Equal(3000000, ratings[0].Votes);
        Assert.Null(ratings[1].Votes);
        Assert.Equal(92, ratings[1].Score);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{\"ratings\":5}")]
    [InlineData("{\"ratings\":[1,\"a\",null]}")]
    public void ParseRatings_BrokenAnswersGiveNothing(string json)
        => Assert.Empty(MdbListHelper.ParseRatings(json));
}
