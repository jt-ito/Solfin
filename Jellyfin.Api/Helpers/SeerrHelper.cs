using System;
using System.Collections.Generic;
using System.Text.Json;
using Jellyfin.Api.Models.SeerrDtos;

namespace Jellyfin.Api.Helpers;

/// <summary>
/// The parts of talking to Seerr that need no network, so they can be tested.
/// </summary>
public static class SeerrHelper
{
    /// <summary>
    /// The most results passed on.
    /// </summary>
    public const int MaxResults = 12;

    /// <summary>
    /// Reads the address an administrator typed. Only http and https addresses are accepted.
    /// </summary>
    /// <param name="url">The address.</param>
    /// <returns>The address without a trailing slash, or null.</returns>
    public static string? NormalizeAddress(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return null;
        }

        return uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
    }

    /// <summary>
    /// Where a title stands, from Seerr's status number.
    /// </summary>
    /// <param name="status">Seerr's status: 2 pending, 3 processing, 4 partially available, 5 available.</param>
    /// <returns>None, Requested, Partial or Available.</returns>
    public static string MapStatus(int? status) => status switch
    {
        5 => "Available",
        4 => "Partial",
        2 or 3 => "Requested",
        _ => "None"
    };

    /// <summary>
    /// Picks the movies and series out of a search or discover answer. People and broken answers are left out.
    /// </summary>
    /// <param name="json">What Seerr answered.</param>
    /// <param name="defaultMediaType">Fallback media type when the endpoint omits mediaType.</param>
    /// <returns>The titles, in Seerr's order.</returns>
    public static IReadOnlyList<SeerrResultDto> ParseSearch(string json, string? defaultMediaType = null)
    {
        var results = new List<SeerrResultDto>();

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("results", out var list)
                || list.ValueKind != JsonValueKind.Array)
            {
                return results;
            }

            foreach (var entry in list.EnumerateArray())
            {
                if (results.Count >= MaxResults)
                {
                    break;
                }

                var type = ReadString(entry, "mediaType") ?? defaultMediaType;
                if (entry.ValueKind != JsonValueKind.Object
                    || (type != "movie" && type != "tv")
                    || !entry.TryGetProperty("id", out var id)
                    || !id.TryGetInt32(out var tmdbId))
                {
                    continue;
                }

                var title = ReadString(entry, type == "movie" ? "title" : "name");
                if (string.IsNullOrWhiteSpace(title))
                {
                    continue;
                }

                var date = ReadString(entry, type == "movie" ? "releaseDate" : "firstAirDate");
                int? status = null;
                if (entry.TryGetProperty("mediaInfo", out var info)
                    && info.ValueKind == JsonValueKind.Object
                    && info.TryGetProperty("status", out var s)
                    && s.TryGetInt32(out var value))
                {
                    status = value;
                }

                results.Add(new SeerrResultDto
                {
                    MediaType = type,
                    TmdbId = tmdbId,
                    Title = title,
                    Year = date is { Length: >= 4 } ? date[..4] : null,
                    Overview = ReadString(entry, "overview"),
                    PosterPath = SafePosterPath(ReadString(entry, "posterPath")),
                    Status = MapStatus(status)
                });
            }
        }
        catch (JsonException)
        {
            results.Clear();
        }

        return results;
    }

    /// <summary>
    /// Whether Seerr lets a user pick the server, quality profile and folder of a request.
    /// </summary>
    /// <param name="permissions">The user's Seerr permission bits.</param>
    /// <returns>True for administrators, request managers and users with advanced requests.</returns>
    public static bool CanChooseServer(int permissions)
        => (permissions & (2 | 16 | 8192)) != 0; // ADMIN, MANAGE_REQUESTS, REQUEST_ADVANCED

    /// <summary>
    /// Builds the body that asks Seerr for a title. A series is asked for with all its seasons.
    /// </summary>
    /// <param name="mediaType">movie or tv.</param>
    /// <param name="tmdbId">The TMDb id.</param>
    /// <param name="is4k">Whether to request the 4K version.</param>
    /// <param name="serverId">Optional destination server id.</param>
    /// <param name="profileId">Optional quality profile id.</param>
    /// <param name="rootFolder">Optional root folder path.</param>
    /// <returns>The JSON body, or null when the request makes no sense.</returns>
    public static string? BuildRequestBody(
        string? mediaType,
        int tmdbId,
        bool is4k = false,
        int? serverId = null,
        int? profileId = null,
        string? rootFolder = null)
    {
        if (tmdbId <= 0 || (mediaType != "movie" && mediaType != "tv"))
        {
            return null;
        }

        var payload = new Dictionary<string, object>
        {
            ["mediaType"] = mediaType,
            ["mediaId"] = tmdbId
        };

        if (mediaType == "tv")
        {
            payload["seasons"] = "all";
        }

        if (is4k)
        {
            payload["is4k"] = true;
        }

        if (serverId.HasValue)
        {
            payload["serverId"] = serverId.Value;
        }

        if (profileId.HasValue)
        {
            payload["profileId"] = profileId.Value;
        }

        if (!string.IsNullOrWhiteSpace(rootFolder))
        {
            payload["rootFolder"] = rootFolder.Trim();
        }

        return JsonSerializer.Serialize(payload);
    }

    /// <summary>
    /// Parses the list of Radarr or Sonarr servers from Seerr's /api/v1/service/{radarr|sonarr} endpoint.
    /// </summary>
    /// <param name="json">The JSON body.</param>
    /// <returns>The parsed server summaries.</returns>
    public static IReadOnlyList<SeerrServiceServerDto> ParseServiceServers(string json)
    {
        var servers = new List<SeerrServiceServerDto>();
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return servers;
            }

            foreach (var entry in document.RootElement.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object
                    || !entry.TryGetProperty("id", out var idEl)
                    || !idEl.TryGetInt32(out var id))
                {
                    continue;
                }

                var server = new SeerrServiceServerDto
                {
                    Id = id,
                    Name = ReadString(entry, "name") ?? $"Server {id}",
                    Is4k = entry.TryGetProperty("is4k", out var is4kEl) && is4kEl.ValueKind == JsonValueKind.True,
                    IsDefault = entry.TryGetProperty("isDefault", out var defEl) && defEl.ValueKind == JsonValueKind.True,
                    ActiveDirectory = ReadString(entry, "activeDirectory")
                };

                if (entry.TryGetProperty("activeProfileId", out var profEl) && profEl.TryGetInt32(out var profId))
                {
                    server.ActiveProfileId = profId;
                }

                servers.Add(server);
            }
        }
        catch (JsonException)
        {
            servers.Clear();
        }

        return servers;
    }

    /// <summary>
    /// Populates quality profiles and root folders from Seerr's /api/v1/service/{radarr|sonarr}/{id} endpoint.
    /// </summary>
    /// <param name="json">The JSON body.</param>
    /// <param name="server">The server DTO to populate.</param>
    public static void ApplyServiceDetail(string json, SeerrServiceServerDto server)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            if (root.TryGetProperty("profiles", out var profilesEl) && profilesEl.ValueKind == JsonValueKind.Array)
            {
                var profiles = new List<SeerrQualityProfileDto>();
                foreach (var entry in profilesEl.EnumerateArray())
                {
                    if (entry.ValueKind == JsonValueKind.Object
                        && entry.TryGetProperty("id", out var idEl)
                        && idEl.TryGetInt32(out var id))
                    {
                        var name = ReadString(entry, "name");
                        if (!string.IsNullOrWhiteSpace(name))
                        {
                            profiles.Add(new SeerrQualityProfileDto { Id = id, Name = name });
                        }
                    }
                }

                server.Profiles = profiles;
            }

            if (root.TryGetProperty("rootFolders", out var foldersEl) && foldersEl.ValueKind == JsonValueKind.Array)
            {
                var folders = new List<SeerrRootFolderDto>();
                foreach (var entry in foldersEl.EnumerateArray())
                {
                    if (entry.ValueKind == JsonValueKind.Object
                        && entry.TryGetProperty("id", out var idEl)
                        && idEl.TryGetInt32(out var id))
                    {
                        var path = ReadString(entry, "path");
                        if (!string.IsNullOrWhiteSpace(path))
                        {
                            long? freeSpace = null;
                            if (entry.TryGetProperty("freeSpace", out var fsEl) && fsEl.TryGetInt64(out var fs))
                            {
                                freeSpace = fs;
                            }

                            folders.Add(new SeerrRootFolderDto { Id = id, Path = path, FreeSpace = freeSpace });
                        }
                    }
                }

                server.RootFolders = folders;
            }
        }
        catch (JsonException)
        {
            // Keep empty lists on malformed JSON.
        }
    }

    /// <summary>
    /// Maps a canonical sort key to Seerr's movie or TV sortBy value.
    /// </summary>
    /// <param name="sortBy">Canonical sort key.</param>
    /// <param name="isTv">Whether the target endpoint is TV.</param>
    /// <returns>The Seerr sortBy query value, or null.</returns>
    public static string? MapSortBy(string? sortBy, bool isTv) => sortBy?.Trim().ToLowerInvariant() switch
    {
        "popularity.desc" => "popularity.desc",
        "popularity.asc" => "popularity.asc",
        "date.desc" => isTv ? "first_air_date.desc" : "primary_release_date.desc",
        "date.asc" => isTv ? "first_air_date.asc" : "primary_release_date.asc",
        "vote_average.desc" => "vote_average.desc",
        "vote_average.asc" => "vote_average.asc",
        "title.asc" => isTv ? "name.asc" : "title.asc",
        "title.desc" => isTv ? "name.desc" : "title.desc",
        _ => null
    };

    /// <summary>
    /// Builds the Seerr discover URL and fallback media type for a category and optional filters.
    /// </summary>
    /// <param name="address">Normalized Seerr base URL.</param>
    /// <param name="category">Discover category.</param>
    /// <param name="page">1-based page number.</param>
    /// <param name="genre">Optional genre id.</param>
    /// <param name="studio">Optional movie studio (company) id.</param>
    /// <param name="network">Optional TV network id.</param>
    /// <param name="sortBy">Optional canonical sort key.</param>
    /// <returns>The request URL and default media type.</returns>
    public static (string Url, string? DefaultMediaType) BuildDiscoverUrl(
        string address,
        string? category,
        int page,
        int? genre = null,
        int? studio = null,
        int? network = null,
        string? sortBy = null)
    {
        var safePage = Math.Clamp(page, 1, 20);
        var normalized = category?.Trim().ToLowerInvariant();
        var isTvCategory = normalized == "tv" || normalized == "upcoming_tv";
        var hasMovieFilter = studio is > 0;
        var hasTvFilter = network is > 0;
        var hasGenre = genre is > 0;

        if (isTvCategory || (hasTvFilter && !hasMovieFilter))
        {
            var mappedSort = MapSortBy(sortBy, true);
            if (normalized == "upcoming_tv" && !hasGenre && !hasTvFilter && mappedSort is null)
            {
                return ($"{address}/api/v1/discover/tv/upcoming?page={safePage}", "tv");
            }

            var url = $"{address}/api/v1/discover/tv?page={safePage}";
            if (hasGenre)
            {
                url += $"&genre={genre!.Value}";
            }

            if (hasTvFilter)
            {
                url += $"&network={network!.Value}";
            }

            if (mappedSort is not null)
            {
                url += $"&sortBy={Uri.EscapeDataString(mappedSort)}";
            }

            return (url, "tv");
        }

        var movieSort = MapSortBy(sortBy, false);
        if (normalized == "movies" || normalized == "upcoming_movies" || hasGenre || hasMovieFilter || movieSort is not null)
        {
            if (normalized == "upcoming_movies" && !hasGenre && !hasMovieFilter && movieSort is null)
            {
                return ($"{address}/api/v1/discover/movies/upcoming?page={safePage}", "movie");
            }

            var url = $"{address}/api/v1/discover/movies?page={safePage}";
            if (hasGenre)
            {
                url += $"&genre={genre!.Value}";
            }

            if (hasMovieFilter)
            {
                url += $"&studio={studio!.Value}";
            }

            if (movieSort is not null)
            {
                url += $"&sortBy={Uri.EscapeDataString(movieSort)}";
            }

            return (url, "movie");
        }

        return ($"{address}/api/v1/discover/trending?page={safePage}", null);
    }

    /// <summary>
    /// Parses the genre list from Seerr's /api/v1/genres/{movie|tv} endpoint.
    /// </summary>
    /// <param name="json">The JSON body from Seerr.</param>
    /// <returns>The parsed genres.</returns>
    public static IReadOnlyList<SeerrGenreDto> ParseGenres(string json)
    {
        var genres = new List<SeerrGenreDto>();
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return genres;
            }

            foreach (var entry in document.RootElement.EnumerateArray())
            {
                if (entry.ValueKind == JsonValueKind.Object
                    && entry.TryGetProperty("id", out var idEl)
                    && idEl.TryGetInt32(out var id))
                {
                    var name = ReadString(entry, "name");
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        genres.Add(new SeerrGenreDto { Id = id, Name = name });
                    }
                }
            }
        }
        catch (JsonException)
        {
            genres.Clear();
        }

        return genres;
    }

    /// <summary>
    /// Checks whether a Seerr radarr/sonarr settings array contains at least one 4K server.
    /// </summary>
    /// <param name="json">The JSON body from Seerr's /settings/radarr or /settings/sonarr endpoint.</param>
    /// <returns>True when at least one server has is4k = true.</returns>
    public static bool Has4kServer(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            foreach (var entry in document.RootElement.EnumerateArray())
            {
                if (entry.ValueKind == JsonValueKind.Object
                    && entry.TryGetProperty("is4k", out var is4kProp)
                    && is4kProp.ValueKind == JsonValueKind.True)
                {
                    return true;
                }
            }
        }
        catch (JsonException)
        {
            return false;
        }

        return false;
    }

    /// <summary>
    /// Parses full movie or series details from Seerr's /movie/{id} or /tv/{id} endpoint.
    /// </summary>
    /// <param name="json">The JSON body from Seerr.</param>
    /// <param name="mediaType">Either "movie" or "tv".</param>
    /// <param name="tmdbId">The TMDb id.</param>
    /// <param name="ratingsJson">Optional JSON body from Seerr's ratings endpoint.</param>
    /// <param name="recommendationsJson">Optional JSON body from Seerr's recommendations endpoint.</param>
    /// <param name="similarJson">Optional JSON body from Seerr's similar endpoint.</param>
    /// <returns>The parsed details.</returns>
    public static SeerrDetailsDto ParseDetails(
        string json,
        string mediaType,
        int tmdbId,
        string? ratingsJson = null,
        string? recommendationsJson = null,
        string? similarJson = null)
    {
        var details = new SeerrDetailsDto
        {
            Enabled = true,
            MediaType = mediaType,
            TmdbId = tmdbId
        };

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return details;
            }

            details.Title = ReadString(root, mediaType == "movie" ? "title" : "name") ?? string.Empty;
            details.Tagline = ReadString(root, "tagline");
            details.Overview = ReadString(root, "overview");
            details.PosterPath = SafePosterPath(ReadString(root, "posterPath"));
            details.BackdropPath = SafePosterPath(ReadString(root, "backdropPath"));
            details.ReleaseStatus = ReadString(root, "status");
            details.OriginalLanguage = ReadString(root, "originalLanguage");

            var date = ReadString(root, mediaType == "movie" ? "releaseDate" : "firstAirDate");
            details.ReleaseDate = date;
            details.Year = date is { Length: >= 4 } ? date[..4] : null;

            if (root.TryGetProperty("runtime", out var rt) && rt.TryGetInt32(out var runtime) && runtime > 0)
            {
                details.RuntimeMinutes = runtime;
            }
            else if (root.TryGetProperty("episodeRunTime", out var ert) && ert.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in ert.EnumerateArray())
                {
                    if (item.TryGetInt32(out var epRun) && epRun > 0)
                    {
                        details.RuntimeMinutes = epRun;
                        break;
                    }
                }
            }

            if (root.TryGetProperty("budget", out var budgetEl) && budgetEl.TryGetInt64(out var budget) && budget > 0)
            {
                details.Budget = budget;
            }

            if (root.TryGetProperty("voteAverage", out var voteEl) && voteEl.TryGetDouble(out var vote) && vote > 0)
            {
                details.VoteAverage = Math.Round(vote, 1);
            }

            if (root.TryGetProperty("mediaInfo", out var info)
                && info.ValueKind == JsonValueKind.Object)
            {
                if (info.TryGetProperty("status", out var s) && s.TryGetInt32(out var statusVal))
                {
                    details.Status = MapStatus(statusVal);
                }

                if (info.TryGetProperty("status4k", out var s4k) && s4k.TryGetInt32(out var status4kVal))
                {
                    details.Status4k = MapStatus(status4kVal);
                }
            }

            details.Genres = ReadNamedArray(root, "genres", 10);
            details.Tags = ReadNamedArray(root, "keywords", 20);
            details.Studios = ReadNamedArray(root, mediaType == "movie" ? "productionCompanies" : "networks", 6);
            details.Countries = ReadNamedArray(root, "productionCountries", 4);
            details.Crew = ReadCrew(root);
            details.Cast = ReadCast(root);
        }
        catch (JsonException)
        {
            // Return partial defaults if Seerr returned malformed JSON.
        }

        if (!string.IsNullOrWhiteSpace(ratingsJson))
        {
            ApplyRatings(details, ratingsJson);
        }

        if (!string.IsNullOrWhiteSpace(recommendationsJson))
        {
            details.Recommendations = [.. ParseSearch(recommendationsJson, mediaType)];
        }

        if (!string.IsNullOrWhiteSpace(similarJson))
        {
            details.Similar = [.. ParseSearch(similarJson, mediaType)];
        }

        return details;
    }

    private static SeerrCastDto[] ReadCast(JsonElement root)
    {
        if (!root.TryGetProperty("credits", out var credits)
            || credits.ValueKind != JsonValueKind.Object
            || !credits.TryGetProperty("cast", out var cast)
            || cast.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var result = new List<SeerrCastDto>();
        foreach (var member in cast.EnumerateArray())
        {
            var name = ReadString(member, "name");
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            result.Add(new SeerrCastDto
            {
                Name = name,
                Character = ReadString(member, "character"),
                ProfilePath = SafePosterPath(ReadString(member, "profilePath"))
            });

            if (result.Count >= 20)
            {
                break;
            }
        }

        return [.. result];
    }

    private static string[] ReadNamedArray(JsonElement root, string propertyName, int max)
    {
        if (!root.TryGetProperty(propertyName, out var arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var list = new List<string>();
        foreach (var item in arr.EnumerateArray())
        {
            if (list.Count >= max)
            {
                break;
            }

            var name = ReadString(item, "name");
            if (!string.IsNullOrWhiteSpace(name))
            {
                list.Add(name);
            }
        }

        return [.. list];
    }

    private static SeerrCrewDto[] ReadCrew(JsonElement root)
    {
        if (!root.TryGetProperty("credits", out var credits)
            || credits.ValueKind != JsonValueKind.Object
            || !credits.TryGetProperty("crew", out var crew)
            || crew.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var wantedJobs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Director",
            "Writer",
            "Screenplay",
            "Story",
            "Creator",
            "Editor",
            "Producer",
            "Executive Producer"
        };

        var result = new List<SeerrCrewDto>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var member in crew.EnumerateArray())
        {
            var job = ReadString(member, "job");
            var name = ReadString(member, "name");
            if (string.IsNullOrWhiteSpace(job) || string.IsNullOrWhiteSpace(name) || !wantedJobs.Contains(job))
            {
                continue;
            }

            var key = $"{job}:{name}";
            if (!seen.Add(key))
            {
                continue;
            }

            result.Add(new SeerrCrewDto { Name = name, Job = job });
            if (result.Count >= 8)
            {
                break;
            }
        }

        return [.. result];
    }

    private static void ApplyRatings(SeerrDetailsDto details, string ratingsJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(ratingsJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            if (root.TryGetProperty("rt", out var rt) && rt.ValueKind == JsonValueKind.Object)
            {
                if (rt.TryGetProperty("criticsScore", out var cs) && cs.TryGetInt32(out var critics))
                {
                    details.RtCriticsScore = critics;
                }

                if (rt.TryGetProperty("audienceScore", out var aus) && aus.TryGetInt32(out var audience))
                {
                    details.RtAudienceScore = audience;
                }
            }

            if (root.TryGetProperty("imdb", out var imdb) && imdb.ValueKind == JsonValueKind.Object)
            {
                if (imdb.TryGetProperty("criticsScore", out var scoreEl))
                {
                    if (scoreEl.ValueKind == JsonValueKind.Number && scoreEl.TryGetDouble(out var d))
                    {
                        details.ImdbRating = d.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
                    }
                    else if (scoreEl.ValueKind == JsonValueKind.String)
                    {
                        details.ImdbRating = scoreEl.GetString();
                    }
                }
            }
        }
        catch (JsonException)
        {
            // Ignore optional ratings parse failures.
        }
    }

    // Only what TMDb paths look like, so nothing odd ends up in an address the browser loads.
    private static string? SafePosterPath(string? path)
        => path is not null && path.Length < 100 && path.StartsWith('/') && !path.Contains("..", StringComparison.Ordinal) && !path.Contains('?', StringComparison.Ordinal)
            ? path
            : null;

    private static string? ReadString(JsonElement entry, string name)
        => entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.String
            ? element.GetString()
            : null;
}
