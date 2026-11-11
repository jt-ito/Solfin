using System.Linq;
using Jellyfin.Api.Helpers;
using Xunit;

namespace Jellyfin.Api.Tests.Helpers;

public class ArrHelperTests
{
    [Fact]
    public void ParseQueue_DescribesEpisodesAndMoviesAndWorksOutProgress()
    {
        const string json = """
            {"records":[
              {"title":"x.s01e02.720p","status":"downloading","size":1000,"sizeleft":250,"timeleft":"00:10:00","trackedDownloadStatus":"ok",
               "series":{"title":"Show"},"episode":{"seasonNumber":1,"episodeNumber":2}},
              {"title":"movie.2020","status":"queued","size":0,"sizeleft":0,"trackedDownloadStatus":"warning","movie":{"title":"Movie","year":2020}},
              {"title":"plain release","status":"paused"}
            ]}
            """;

        var queue = ArrHelper.ParseQueue(json, "Sonarr");
        Assert.Equal(["Show S01E02", "Movie (2020)", "plain release"], queue.Select(q => q.Title));
        Assert.Equal(75, queue[0].Progress);
        Assert.Equal("00:10:00", queue[0].TimeLeft);
        Assert.False(queue[0].Problem);
        Assert.Equal(0, queue[1].Progress);
        Assert.True(queue[1].Problem);
        Assert.All(queue, q => Assert.Equal("Sonarr", q.Service));
    }

    [Fact]
    public void ParseQueue_SurvivesNonsense()
    {
        Assert.Empty(ArrHelper.ParseQueue("nope", "Radarr"));
        Assert.Empty(ArrHelper.ParseQueue("[]", "Radarr"));
        Assert.Empty(ArrHelper.ParseQueue("{\"records\":5}", "Radarr"));
    }

    [Fact]
    public void ParseUpcoming_SkipsWhatIsDownloadedAndSortsByDate()
    {
        const string episodes = """
            [{"title":"b","seasonNumber":1,"episodeNumber":3,"airDateUtc":"2026-05-10T01:00:00Z","hasFile":false,"series":{"title":"Show"}},
             {"title":"a","seasonNumber":1,"episodeNumber":2,"airDateUtc":"2026-05-03T01:00:00Z","hasFile":false,"series":{"title":"Show"}},
             {"title":"c","seasonNumber":1,"episodeNumber":1,"airDateUtc":"2026-05-01T01:00:00Z","hasFile":true,"series":{"title":"Show"}}]
            """;
        var upcoming = ArrHelper.ParseUpcoming(episodes, "Sonarr");
        Assert.Equal(["Show S01E02", "Show S01E03"], upcoming.Select(u => u.Title));

        const string movies = """
            [{"title":"Film","year":2026,"inCinemas":"2026-04-01T00:00:00Z","digitalRelease":"2026-06-01T00:00:00Z","hasFile":false},
             {"title":"No date","year":2026,"hasFile":false}]
            """;
        var film = Assert.Single(ArrHelper.ParseUpcoming(movies, "Radarr"));
        Assert.Equal("Film (2026)", film.Title);
        Assert.Equal(6, film.Date.Month);
    }

    [Fact]
    public void ReadSeriesSlug_OnlyAcceptsSafeSlugs()
    {
        Assert.Equal("the-show-123", ArrHelper.ReadSeriesSlug("""[{"titleSlug":"the-show-123"}]"""));
        Assert.Null(ArrHelper.ReadSeriesSlug("""[{"titleSlug":"../x?y"}]"""));
        Assert.Null(ArrHelper.ReadSeriesSlug("[]"));
        Assert.Null(ArrHelper.ReadSeriesSlug("nope"));
    }

    [Fact]
    public void HasMovie_NeedsANonEmptyArray()
    {
        Assert.True(ArrHelper.HasMovie("""[{"id":1}]"""));
        Assert.False(ArrHelper.HasMovie("[]"));
        Assert.False(ArrHelper.HasMovie("nope"));
    }
}
