using System.Linq;
using Jellyfin.Api.Helpers;
using Xunit;

namespace Jellyfin.Api.Tests.Helpers;

public class SeerrHelperTests
{
    [Theory]
    [InlineData("http://seerr:5055", "http://seerr:5055")]
    [InlineData("  https://seerr.example.com/  ", "https://seerr.example.com")]
    [InlineData("https://example.com/seerr/", "https://example.com/seerr")]
    [InlineData("ftp://seerr", null)]
    [InlineData("seerr:5055", null)]
    [InlineData("http://user:pass@seerr", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void NormalizeAddress_OnlyAcceptsPlainWebAddresses(string? input, string? expected)
        => Assert.Equal(expected, SeerrHelper.NormalizeAddress(input));

    [Theory]
    [InlineData(5, "Available")]
    [InlineData(4, "Partial")]
    [InlineData(2, "Requested")]
    [InlineData(3, "Requested")]
    [InlineData(1, "None")]
    [InlineData(6, "None")]
    [InlineData(null, "None")]
    public void MapStatus_Maps(int? status, string expected)
        => Assert.Equal(expected, SeerrHelper.MapStatus(status));

    [Fact]
    public void ParseSearch_KeepsMoviesAndSeriesOnly()
    {
        const string Json = """
            {"page":1,"results":[
              {"id":278,"mediaType":"movie","title":"Heat","releaseDate":"1995-12-15","posterPath":"/a.jpg","overview":"Cops.","mediaInfo":{"status":5}},
              {"id":1396,"mediaType":"tv","name":"Show","firstAirDate":"2008-01-20","posterPath":"/../x","mediaInfo":{"status":3}},
              {"id":5,"mediaType":"person","name":"Someone"},
              {"id":7,"mediaType":"movie","title":""},
              {"mediaType":"movie","title":"No id"}
            ]}
            """;

        var results = SeerrHelper.ParseSearch(Json);

        Assert.Equal(new[] { "Heat", "Show" }, results.Select(r => r.Title));
        Assert.Equal("1995", results[0].Year);
        Assert.Equal("Available", results[0].Status);
        Assert.Equal("/a.jpg", results[0].PosterPath);
        Assert.Equal("tv", results[1].MediaType);
        Assert.Equal("Requested", results[1].Status);
        Assert.Null(results[1].PosterPath);
    }

    [Fact]
    public void ParseSearch_IsCapped()
    {
        var entries = string.Join(",", Enumerable.Range(1, 40).Select(i => $"{{\"id\":{i},\"mediaType\":\"movie\",\"title\":\"M{i}\"}}"));

        Assert.Equal(SeerrHelper.MaxResults, SeerrHelper.ParseSearch($"{{\"results\":[{entries}]}}").Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("nope")]
    [InlineData("[]")]
    [InlineData("{\"results\":3}")]
    public void ParseSearch_BrokenAnswersGiveNothing(string json)
        => Assert.Empty(SeerrHelper.ParseSearch(json));

    [Theory]
    [InlineData("movie", 278, "{\"mediaType\":\"movie\",\"mediaId\":278}")]
    [InlineData("tv", 1396, "{\"mediaType\":\"tv\",\"mediaId\":1396,\"seasons\":\"all\"}")]
    [InlineData("person", 5, null)]
    [InlineData("movie", 0, null)]
    [InlineData(null, 5, null)]
    public void BuildRequestBody_OnlyForRealTitles(string? type, int id, string? expected)
        => Assert.Equal(expected, SeerrHelper.BuildRequestBody(type, id));
}
