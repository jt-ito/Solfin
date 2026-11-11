using System.Linq;
using Jellyfin.Api.Helpers;
using Xunit;

namespace Jellyfin.Api.Tests.Helpers;

public class TmdbExtrasHelperTests
{
    private const string Providers = """
        {"results":{"US":{"link":"https://www.themoviedb.org/movie/603/watch?locale=US",
          "flatrate":[{"provider_name":"Netflix","logo_path":"/a.jpg"},{"provider_name":"Netflix","logo_path":"/a.jpg"}],
          "ads":[{"provider_name":"Tubi","logo_path":"/../evil"}],
          "rent":[{"provider_name":"Apple TV","logo_path":"/b.jpg"}]},
          "SE":{"link":"https://evil.example/x","buy":[{"provider_name":"Viaplay"}]}}}
        """;

    [Theory]
    [InlineData(false, "603", "reviews", "movie/603/reviews")]
    [InlineData(true, "1396", "watch/providers", "tv/1396/watch/providers")]
    [InlineData(false, "6 03", "reviews", null)]
    [InlineData(false, "../603", "reviews", null)]
    [InlineData(false, "603", "credits", null)]
    [InlineData(false, null, "reviews", null)]
    public void BuildPath_OnlyAcceptsDigitsAndKnownKinds(bool series, string? id, string what, string? expected)
        => Assert.Equal(expected, TmdbExtrasHelper.BuildPath(series, id, what));

    [Theory]
    [InlineData("se", "SE")]
    [InlineData("US", "US")]
    [InlineData("USA", null)]
    [InlineData("1a", null)]
    [InlineData(null, null)]
    public void NormalizeCountry_NeedsTwoLetters(string? input, string? expected)
        => Assert.Equal(expected, TmdbExtrasHelper.NormalizeCountry(input));

    [Fact]
    public void ParseProviders_GroupsDedupesAndDropsUnsafeLogos()
    {
        var us = TmdbExtrasHelper.ParseProviders(Providers, "US")!;
        Assert.Equal(["Netflix"], us.Stream.Select(p => p.Name));
        Assert.Equal("/a.jpg", us.Stream[0].LogoPath);
        Assert.Equal("Tubi", Assert.Single(us.Free).Name);
        Assert.Null(us.Free[0].LogoPath);
        Assert.Equal("Apple TV", Assert.Single(us.Rent).Name);
        Assert.Equal("https://www.themoviedb.org/movie/603/watch?locale=US", us.Link);
    }

    [Fact]
    public void ParseProviders_DropsForeignLinksAndMissingCountries()
    {
        Assert.Null(TmdbExtrasHelper.ParseProviders(Providers, "SE")!.Link);
        Assert.Null(TmdbExtrasHelper.ParseProviders(Providers, "DE"));
        Assert.Null(TmdbExtrasHelper.ParseProviders("not json", "US"));
        Assert.Null(TmdbExtrasHelper.ParseProviders("""{"results":{"US":{"link":"https://www.themoviedb.org/x"}}}""", "US"));
    }

    [Fact]
    public void ParseReviews_KeepsRatingsTrimsTextAndCapsTheCount()
    {
        var long_ = new string('a', 3000);
        var json = $$$"""
            {"results":[
              {"author":"ann","content":"  Great\r\nfilm ","created_at":"2024-05-06T10:00:00.000Z","url":"https://www.themoviedb.org/review/1","author_details":{"rating":8.0}},
              {"author":"bob","content":"{{{long_}}}","url":"javascript:alert(1)","author_details":{"rating":null}},
              {"author":"cy","content":"   "},
              {"author":"di","content":"x","author_details":{"rating":42}}
            ]}
            """;

        var reviews = TmdbExtrasHelper.ParseReviews(json);
        Assert.Equal(3, reviews.Count);
        Assert.Equal("Great\nfilm", reviews[0].Content);
        Assert.Equal(8.0, reviews[0].Rating);
        Assert.Equal("2024-05-06", reviews[0].Date);
        Assert.Equal(TmdbExtrasHelper.MaxReviewLength + 3, reviews[1].Content.Length);
        Assert.Null(reviews[1].Url);
        Assert.Null(reviews[1].Rating);
        Assert.Null(reviews[2].Rating);

        var many = "{\"results\":[" + string.Join(',', Enumerable.Repeat("{\"author\":\"a\",\"content\":\"x\"}", 30)) + "]}";
        Assert.Equal(TmdbExtrasHelper.MaxReviews, TmdbExtrasHelper.ParseReviews(many).Count);
        Assert.Empty(TmdbExtrasHelper.ParseReviews("nope"));
    }
}
