using System.Linq;
using Jellyfin.Api.Helpers;
using Xunit;

namespace Jellyfin.Api.Tests.Helpers;

public class SeerrHelperTests
{
    [Theory]
    [InlineData(32, false)]
    [InlineData(2, true)]
    [InlineData(8192 + 32, true)]
    public void CanChooseServer_OnlyWithTheSeerrPermission(int permissions, bool expected)
        => Assert.Equal(expected, SeerrHelper.CanChooseServer(permissions));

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

    [Theory]
    [InlineData("movie", 278, "{\"mediaType\":\"movie\",\"mediaId\":278,\"is4k\":true}")]
    [InlineData("tv", 1396, "{\"mediaType\":\"tv\",\"mediaId\":1396,\"seasons\":\"all\",\"is4k\":true}")]
    public void BuildRequestBody_4k_IncludesIs4k(string type, int id, string expected)
        => Assert.Equal(expected, SeerrHelper.BuildRequestBody(type, id, is4k: true));

    [Theory]
    [InlineData("[{\"id\":0,\"is4k\":false},{\"id\":1,\"is4k\":true}]", true)]
    [InlineData("[{\"id\":0,\"is4k\":false}]", false)]
    [InlineData("[]", false)]
    [InlineData("not json", false)]
    public void Has4kServer_Detects4kConfiguration(string json, bool expected)
        => Assert.Equal(expected, SeerrHelper.Has4kServer(json));

    [Fact]
    public void BuildRequestBody_IncludesAdvancedOptionsWhenProvided()
    {
        var json = SeerrHelper.BuildRequestBody("movie", 278, is4k: true, serverId: 2, profileId: 6, rootFolder: "/movies-4k");
        Assert.Equal("{\"mediaType\":\"movie\",\"mediaId\":278,\"is4k\":true,\"serverId\":2,\"profileId\":6,\"rootFolder\":\"/movies-4k\"}", json);
    }

    [Fact]
    public void ParseServiceServers_AndApplyServiceDetail_ParsesServersProfilesAndRootFolders()
    {
        const string ListJson = "[{\"id\":0,\"name\":\"radarr_movie\",\"is4k\":false,\"isDefault\":true,\"activeProfileId\":4,\"activeDirectory\":\"/downloads/movie\"}]";
        const string DetailJson = "{\"profiles\":[{\"id\":4,\"name\":\"HD-1080p\"}],\"rootFolders\":[{\"id\":1,\"path\":\"/downloads/movie\",\"freeSpace\":1099511627776}]}";

        var servers = SeerrHelper.ParseServiceServers(ListJson);
        Assert.Single(servers);
        Assert.Equal("radarr_movie", servers[0].Name);
        Assert.True(servers[0].IsDefault);
        Assert.Equal(4, servers[0].ActiveProfileId);

        SeerrHelper.ApplyServiceDetail(DetailJson, servers[0]);
        Assert.Single(servers[0].Profiles);
        Assert.Equal("HD-1080p", servers[0].Profiles[0].Name);
        Assert.Single(servers[0].RootFolders);
        Assert.Equal("/downloads/movie", servers[0].RootFolders[0].Path);
    }

    [Fact]
    public void ParseGenres_ParsesValidGenres()
    {
        const string Json = "[{\"id\":28,\"name\":\"Action\"},{\"id\":35,\"name\":\"Comedy\"},{\"id\":99}]";
        var genres = SeerrHelper.ParseGenres(Json);
        Assert.Equal(2, genres.Count);
        Assert.Equal(28, genres[0].Id);
        Assert.Equal("Action", genres[0].Name);
    }

    [Theory]
    [InlineData("movies", 1, 28, 2, null, "https://seerr/api/v1/discover/movies?page=1&genre=28&studio=2", "movie")]
    [InlineData("tv", 2, 18, null, 49, "https://seerr/api/v1/discover/tv?page=2&genre=18&network=49", "tv")]
    [InlineData("trending", 1, null, null, null, "https://seerr/api/v1/discover/trending?page=1", null)]
    public void BuildDiscoverUrl_AppliesGenreStudioAndNetworkFilters(
        string category,
        int page,
        int? genre,
        int? studio,
        int? network,
        string expectedUrl,
        string? expectedType)
    {
        var (url, mediaType) = SeerrHelper.BuildDiscoverUrl("https://seerr", category, page, genre, studio, network);
        Assert.Equal(expectedUrl, url);
        Assert.Equal(expectedType, mediaType);
    }

    [Theory]
    [InlineData("movies", "date.desc", "https://seerr/api/v1/discover/movies?page=1&sortBy=primary_release_date.desc")]
    [InlineData("tv", "date.asc", "https://seerr/api/v1/discover/tv?page=1&sortBy=first_air_date.asc")]
    [InlineData("tv", "title.asc", "https://seerr/api/v1/discover/tv?page=1&sortBy=name.asc")]
    [InlineData("movies", "vote_average.desc", "https://seerr/api/v1/discover/movies?page=1&sortBy=vote_average.desc")]
    public void BuildDiscoverUrl_AppliesSortBy(string category, string sortBy, string expectedUrl)
    {
        var (url, _) = SeerrHelper.BuildDiscoverUrl("https://seerr", category, 1, sortBy: sortBy);
        Assert.Equal(expectedUrl, url);
    }
}
