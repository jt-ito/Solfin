using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Api.Extensions;
using Jellyfin.Api.Helpers;
using Jellyfin.Api.Models.SeerrDtos;
using Jellyfin.Data.Enums;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Api.Controllers;

/// <summary>
/// Search for movies and series in Seerr (Jellyseerr or Overseerr) and request the ones that are missing.
/// The API key stays on the server. Requests are made as the signed in user, so Seerr's own permissions,
/// quotas and approval rules apply to them; a user Seerr does not know can not request anything.
/// </summary>
[Route("Seerr")]
[Authorize]
public class SeerrController : BaseJellyfinApiController
{
    private static readonly TimeSpan _userCache = TimeSpan.FromHours(1);

    private readonly IServerConfigurationManager _configurationManager;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IMemoryCache _cache;
    private readonly ILibraryManager _libraryManager;
    private readonly IUserManager _userManager;
    private readonly ILogger<SeerrController> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="SeerrController"/> class.
    /// </summary>
    /// <param name="configurationManager">Instance of the <see cref="IServerConfigurationManager"/> interface.</param>
    /// <param name="httpClientFactory">Instance of the <see cref="IHttpClientFactory"/> interface.</param>
    /// <param name="cache">Instance of the <see cref="IMemoryCache"/> interface.</param>
    /// <param name="libraryManager">Instance of the <see cref="ILibraryManager"/> interface.</param>
    /// <param name="userManager">Instance of the <see cref="IUserManager"/> interface.</param>
    /// <param name="logger">Instance of the <see cref="ILogger{SeerrController}"/> interface.</param>
    public SeerrController(
        IServerConfigurationManager configurationManager,
        IHttpClientFactory httpClientFactory,
        IMemoryCache cache,
        ILibraryManager libraryManager,
        IUserManager userManager,
        ILogger<SeerrController> logger)
    {
        _configurationManager = configurationManager;
        _httpClientFactory = httpClientFactory;
        _cache = cache;
        _libraryManager = libraryManager;
        _userManager = userManager;
        _logger = logger;
    }

    /// <summary>
    /// Searches Seerr. Empty, and not enabled, when Seerr is switched off or not set up.
    /// </summary>
    /// <param name="query">What to search for.</param>
    /// <param name="cancellationToken">The request was cancelled.</param>
    /// <response code="200">The titles found.</response>
    /// <returns>Whether Seerr is on, and the titles.</returns>
    [HttpGet("Search")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<SeerrSearchDto>> Search([FromQuery] string? query, CancellationToken cancellationToken)
    {
        if (!TryGetSettings(out var address, out var apiKey))
        {
            return new SeerrSearchDto();
        }

        var result = new SeerrSearchDto { Enabled = true };
        if (string.IsNullOrWhiteSpace(query) || query.Length > 200)
        {
            return result;
        }

        var response = await Send(HttpMethod.Get, $"{address}/api/v1/search?query={Uri.EscapeDataString(query.Trim())}&page=1", apiKey, null, null, cancellationToken).ConfigureAwait(false);
        if (response is { Status: HttpStatusCode.OK })
        {
            result.Results = [.. SeerrHelper.ParseSearch(response.Body)];
        }

        return result;
    }

    /// <summary>
    /// Lists trending, popular, or upcoming titles from Seerr's discover endpoints.
    /// </summary>
    /// <param name="category">Discover category: trending, movies, tv, upcoming_movies, or upcoming_tv.</param>
    /// <param name="page">Result page (1-20).</param>
    /// <param name="genre">Optional TMDb genre id filter.</param>
    /// <param name="studio">Optional TMDb movie studio (company) id filter.</param>
    /// <param name="network">Optional TMDb TV network id filter.</param>
    /// <param name="sortBy">Optional canonical sort key (e.g. popularity.desc, date.desc, vote_average.desc, title.asc).</param>
    /// <param name="cancellationToken">The request was cancelled.</param>
    /// <response code="200">Whether Seerr is on, and the discovered titles.</response>
    /// <returns>Whether Seerr is on, and the titles.</returns>
    [HttpGet("Discover")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<SeerrSearchDto>> Discover(
        [FromQuery] string? category = "trending",
        [FromQuery] int page = 1,
        [FromQuery] int? genre = null,
        [FromQuery] int? studio = null,
        [FromQuery] int? network = null,
        [FromQuery] string? sortBy = null,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetSettings(out var address, out var apiKey))
        {
            return new SeerrSearchDto();
        }

        var result = new SeerrSearchDto { Enabled = true };

        if (studio is > 0 && network is > 0)
        {
            var (movieUrl, _) = SeerrHelper.BuildDiscoverUrl(address, "movies", page, genre, studio, null, sortBy);
            var (tvUrl, _) = SeerrHelper.BuildDiscoverUrl(address, "tv", page, genre, null, network, sortBy);
            var movieTask = Send(HttpMethod.Get, movieUrl, apiKey, null, null, cancellationToken);
            var tvTask = Send(HttpMethod.Get, tvUrl, apiKey, null, null, cancellationToken);
            await Task.WhenAll(movieTask, tvTask).ConfigureAwait(false);

            var movieResp = await movieTask.ConfigureAwait(false);
            var tvResp = await tvTask.ConfigureAwait(false);
            var movies = movieResp is { Status: HttpStatusCode.OK } ? SeerrHelper.ParseSearch(movieResp.Body, "movie") : [];
            var shows = tvResp is { Status: HttpStatusCode.OK } ? SeerrHelper.ParseSearch(tvResp.Body, "tv") : [];

            var merged = new List<SeerrResultDto>(SeerrHelper.MaxResults);
            var max = Math.Max(movies.Count, shows.Count);
            for (var i = 0; i < max && merged.Count < SeerrHelper.MaxResults; i++)
            {
                if (i < movies.Count)
                {
                    merged.Add(movies[i]);
                }

                if (i < shows.Count && merged.Count < SeerrHelper.MaxResults)
                {
                    merged.Add(shows[i]);
                }
            }

            result.Results = [.. merged];
            return result;
        }

        var (path, defaultMediaType) = SeerrHelper.BuildDiscoverUrl(address, category, page, genre, studio, network, sortBy);
        var response = await Send(HttpMethod.Get, path, apiKey, null, null, cancellationToken).ConfigureAwait(false);
        if (response is { Status: HttpStatusCode.OK })
        {
            result.Results = [.. SeerrHelper.ParseSearch(response.Body, defaultMediaType)];
        }

        return result;
    }

    /// <summary>
    /// Lists available genres from Seerr for movies or series.
    /// </summary>
    /// <param name="mediaType">Either "movie" or "tv".</param>
    /// <param name="cancellationToken">The request was cancelled.</param>
    /// <response code="200">The genres.</response>
    /// <returns>The genres for the requested media type.</returns>
    [HttpGet("Genres")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<SeerrGenreDto>>> GetGenres(
        [FromQuery] string mediaType = "movie",
        CancellationToken cancellationToken = default)
    {
        if (!TryGetSettings(out var address, out var apiKey))
        {
            return Array.Empty<SeerrGenreDto>();
        }

        var type = mediaType?.Trim().ToLowerInvariant() == "tv" ? "tv" : "movie";
        var cacheKey = $"seerr-genres-{address}-{type}";
        if (_cache.TryGetValue(cacheKey, out IReadOnlyList<SeerrGenreDto>? cached) && cached is not null)
        {
            return Ok(cached);
        }

        var response = await Send(HttpMethod.Get, $"{address}/api/v1/genres/{type}", apiKey, null, null, cancellationToken).ConfigureAwait(false);
        var genres = response is { Status: HttpStatusCode.OK }
            ? SeerrHelper.ParseGenres(response.Body)
            : [];

        if (genres.Count > 0)
        {
            _cache.Set(cacheKey, genres, TimeSpan.FromHours(1));
        }

        return Ok(genres);
    }

    /// <summary>
    /// Gets full movie or series details from Seerr, plus local Jellyfin item id if present on the server.
    /// </summary>
    /// <param name="mediaType">Either "movie" or "tv".</param>
    /// <param name="tmdbId">The TMDb id.</param>
    /// <param name="cancellationToken">The request was cancelled.</param>
    /// <response code="200">The item details.</response>
    /// <response code="400">Invalid mediaType or tmdbId.</response>
    /// <returns>A <see cref="SeerrDetailsDto"/>.</returns>
    [HttpGet("Details")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<SeerrDetailsDto>> Details(
        [FromQuery] string mediaType,
        [FromQuery] int tmdbId,
        CancellationToken cancellationToken)
    {
        var type = mediaType?.Trim().ToLowerInvariant();
        if ((type != "movie" && type != "tv") || tmdbId <= 0)
        {
            return BadRequest();
        }

        if (!TryGetSettings(out var address, out var apiKey))
        {
            return new SeerrDetailsDto();
        }

        var detailTask = Send(HttpMethod.Get, $"{address}/api/v1/{type}/{tmdbId}", apiKey, null, null, cancellationToken);
        var ratingsUrl = type == "movie"
            ? $"{address}/api/v1/movie/{tmdbId}/ratingscombined"
            : $"{address}/api/v1/tv/{tmdbId}/ratings";
        var ratingsTask = Send(HttpMethod.Get, ratingsUrl, apiKey, null, null, cancellationToken);
        var recommendationsTask = Send(HttpMethod.Get, $"{address}/api/v1/{type}/{tmdbId}/recommendations?page=1", apiKey, null, null, cancellationToken);
        var similarTask = Send(HttpMethod.Get, $"{address}/api/v1/{type}/{tmdbId}/similar?page=1", apiKey, null, null, cancellationToken);
        var has4kTask = Has4kServerAsync(address, apiKey, type, cancellationToken);

        await Task.WhenAll(detailTask, ratingsTask, recommendationsTask, similarTask, has4kTask).ConfigureAwait(false);

        var detailResp = await detailTask.ConfigureAwait(false);
        if (detailResp is not { Status: HttpStatusCode.OK })
        {
            return new SeerrDetailsDto { Enabled = true, MediaType = type, TmdbId = tmdbId };
        }

        var ratingsResp = await ratingsTask.ConfigureAwait(false);
        var recommendationsResp = await recommendationsTask.ConfigureAwait(false);
        var similarResp = await similarTask.ConfigureAwait(false);
        var dto = SeerrHelper.ParseDetails(
            detailResp.Body,
            type,
            tmdbId,
            ratingsResp is { Status: HttpStatusCode.OK } ? ratingsResp.Body : null,
            recommendationsResp is { Status: HttpStatusCode.OK } ? recommendationsResp.Body : null,
            similarResp is { Status: HttpStatusCode.OK } ? similarResp.Body : null);
        dto.Is4kEnabled = await has4kTask.ConfigureAwait(false);

        var user = _userManager.GetUserById(User.GetUserId());
        if (user is not null)
        {
            var localMatches = _libraryManager.GetItemList(new InternalItemsQuery(user)
            {
                IncludeItemTypes = [type == "tv" ? BaseItemKind.Series : BaseItemKind.Movie],
                HasAnyProviderId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    { "Tmdb", tmdbId.ToString(System.Globalization.CultureInfo.InvariantCulture) }
                },
                Limit = 1
            });

            if (localMatches.Count > 0)
            {
                dto.JellyfinItemId = localMatches[0].Id;
            }
        }

        return dto;
    }

    /// <summary>
    /// Gets configured destination servers, quality profiles, and root folders from Seerr for a media type.
    /// </summary>
    /// <param name="mediaType">Either "movie" or "tv".</param>
    /// <param name="cancellationToken">The request was cancelled.</param>
    /// <response code="200">The available request options.</response>
    /// <response code="400">Invalid mediaType.</response>
    /// <returns>The configured servers and their profiles/root folders.</returns>
    [HttpGet("RequestOptions")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<SeerrRequestOptionsDto>> GetRequestOptions(
        [FromQuery] string mediaType,
        CancellationToken cancellationToken)
    {
        var type = mediaType?.Trim().ToLowerInvariant();
        if (type != "movie" && type != "tv")
        {
            return BadRequest();
        }

        if (!TryGetSettings(out var address, out var apiKey))
        {
            return new SeerrRequestOptionsDto();
        }

        // Server, quality and folder are only offered to those Seerr lets choose them.
        var (_, _, canChoose) = await FindSeerrUser(address, apiKey, User.GetUserId(), cancellationToken).ConfigureAwait(false);
        if (!canChoose)
        {
            return new SeerrRequestOptionsDto { Enabled = true };
        }

        var service = type == "tv" ? "sonarr" : "radarr";
        var cacheKey = $"seerr-options-{address}-{service}";
        if (_cache.TryGetValue(cacheKey, out SeerrRequestOptionsDto? cached) && cached is not null)
        {
            return cached;
        }

        var listResp = await Send(HttpMethod.Get, $"{address}/api/v1/service/{service}", apiKey, null, null, cancellationToken).ConfigureAwait(false);
        if (listResp is not { Status: HttpStatusCode.OK })
        {
            return new SeerrRequestOptionsDto { Enabled = true };
        }

        var servers = SeerrHelper.ParseServiceServers(listResp.Body);
        var detailTasks = new Task<SeerrResponse?>[servers.Count];
        for (var i = 0; i < servers.Count; i++)
        {
            detailTasks[i] = Send(HttpMethod.Get, $"{address}/api/v1/service/{service}/{servers[i].Id}", apiKey, null, null, cancellationToken);
        }

        await Task.WhenAll(detailTasks).ConfigureAwait(false);
        for (var i = 0; i < servers.Count; i++)
        {
            var detailResp = await detailTasks[i].ConfigureAwait(false);
            if (detailResp is { Status: HttpStatusCode.OK })
            {
                SeerrHelper.ApplyServiceDetail(detailResp.Body, servers[i]);
            }
        }

        var options = new SeerrRequestOptionsDto
        {
            Enabled = true,
            Servers = servers
        };
        _cache.Set(cacheKey, options, TimeSpan.FromMinutes(2));
        return options;
    }

    /// <summary>
    /// Requests a movie or series as the signed in user.
    /// </summary>
    /// <param name="request">What to request.</param>
    /// <param name="cancellationToken">The request was cancelled.</param>
    /// <response code="200">How it went.</response>
    /// <response code="400">The request makes no sense, or Seerr is not set up.</response>
    /// <returns>Requested, AlreadyRequested, NotLinked, NotAllowed or Failed.</returns>
    [HttpPost("Request")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<SeerrRequestResultDto>> RequestMedia([FromBody] SeerrRequestDto request, CancellationToken cancellationToken)
    {
        if (SeerrHelper.BuildRequestBody(request.MediaType, request.TmdbId) is null || !TryGetSettings(out var address, out var apiKey))
        {
            return BadRequest();
        }

        var (seerrUserId, notLinked, canChoose) = await FindSeerrUser(address, apiKey, User.GetUserId(), cancellationToken).ConfigureAwait(false);
        if (seerrUserId is null)
        {
            // Only a user Seerr really does not know is "not linked"; a wrong key or an unreachable Seerr is a failure.
            return new SeerrRequestResultDto { Result = notLinked ? "NotLinked" : "Failed" };
        }

        // The request is sent with the server's key, so what Seerr only hides in its own pages is checked here.
        var body = SeerrHelper.BuildRequestBody(
            request.MediaType,
            request.TmdbId,
            request.Is4k,
            canChoose ? request.ServerId : null,
            canChoose ? request.ProfileId : null,
            canChoose ? request.RootFolder : null);

        var response = await Send(HttpMethod.Post, $"{address}/api/v1/request", apiKey, seerrUserId, body, cancellationToken).ConfigureAwait(false);
        var result = response?.Status switch
        {
            HttpStatusCode.OK or HttpStatusCode.Created => "Requested",
            HttpStatusCode.Conflict => "AlreadyRequested",
            HttpStatusCode.Forbidden => "NotAllowed",
            _ => "Failed"
        };

        return new SeerrRequestResultDto { Result = result };
    }

    private async Task<bool> Has4kServerAsync(string address, string apiKey, string mediaType, CancellationToken cancellationToken)
    {
        var service = mediaType == "tv" ? "sonarr" : "radarr";
        var cacheKey = $"seerr-4k-{address}-{service}";
        if (_cache.TryGetValue(cacheKey, out bool cached))
        {
            return cached;
        }

        var response = await Send(HttpMethod.Get, $"{address}/api/v1/settings/{service}", apiKey, null, null, cancellationToken).ConfigureAwait(false);
        var has4k = response is { Status: HttpStatusCode.OK } && SeerrHelper.Has4kServer(response.Body);
        _cache.Set(cacheKey, has4k, TimeSpan.FromMinutes(5));
        return has4k;
    }

    private bool TryGetSettings(out string address, out string apiKey)
    {
        var config = _configurationManager.Configuration;
        address = SeerrHelper.NormalizeAddress(config.SeerrUrl) ?? string.Empty;
        apiKey = config.SeerrApiKey?.Trim() ?? string.Empty;
        return config.SeerrEnabled && address.Length > 0 && apiKey.Length > 0;
    }

    // Seerr keeps its own list of users; the Jellyfin ones are matched by their Jellyfin id.
    private async Task<(string? Id, bool NotLinked, bool CanChoose)> FindSeerrUser(string address, string apiKey, Guid jellyfinUserId, CancellationToken cancellationToken)
    {
        var cacheKey = $"seerr-user-{jellyfinUserId}";
        if (_cache.TryGetValue(cacheKey, out (string Id, bool CanChoose) known))
        {
            return (known.Id, false, known.CanChoose);
        }

        var response = await Send(HttpMethod.Get, $"{address}/api/v1/user/jellyfin/{jellyfinUserId:N}", apiKey, null, null, cancellationToken).ConfigureAwait(false);
        if (response is not { Status: HttpStatusCode.OK })
        {
            return (null, response is { Status: HttpStatusCode.NotFound }, false);
        }

        try
        {
            using var document = JsonDocument.Parse(response.Body);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("id", out var id)
                && id.TryGetInt32(out var value))
            {
                var seerrId = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var canChoose = document.RootElement.TryGetProperty("permissions", out var permissions)
                    && permissions.TryGetInt32(out var bits)
                    && SeerrHelper.CanChooseServer(bits);
                _cache.Set(cacheKey, (seerrId, canChoose), _userCache);
                return (seerrId, false, canChoose);
            }
        }
        catch (JsonException)
        {
            // Not what Seerr should answer with; treated as unknown.
        }

        return (null, false, false);
    }

    private async Task<SeerrResponse?> Send(HttpMethod method, string url, string apiKey, string? actAsUser, string? json, CancellationToken cancellationToken)
    {
        try
        {
            using var client = _httpClientFactory.CreateClient(NamedClient.Default);
            client.Timeout = TimeSpan.FromSeconds(15);
            using var message = new HttpRequestMessage(method, url);
            message.Headers.Add("X-Api-Key", apiKey);
            if (actAsUser is not null)
            {
                message.Headers.Add("X-Api-User", actAsUser);
            }

            if (json is not null)
            {
                message.Content = new StringContent(json, Encoding.UTF8, "application/json");
            }

            using var response = await client.SendAsync(message, cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                // The key is never logged, only what came back.
                _logger.LogWarning("Seerr answered {Status} to {Method} {Path}", (int)response.StatusCode, method, new Uri(url).AbsolutePath);
            }

            return new SeerrResponse(response.StatusCode, body);
        }
        catch (Exception ex) when ((ex is HttpRequestException or TaskCanceledException or UriFormatException) && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("Seerr could not be reached: {Message}", ex.Message);
            return null;
        }
    }

    private sealed record SeerrResponse(HttpStatusCode Status, string Body);
}
