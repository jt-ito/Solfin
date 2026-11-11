using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Api.Helpers;
using Jellyfin.Api.Models.ArrDtos;
using MediaBrowser.Common.Api;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Api.Controllers;

/// <summary>
/// Sonarr and Radarr, for administrators: links to a title in them and what they are downloading.
/// The API keys stay on the server.
/// </summary>
[Route("Arr")]
[Authorize(Policy = Policies.RequiresElevation)]
public class ArrController : BaseJellyfinApiController
{
    private static readonly TimeSpan _linkCache = TimeSpan.FromMinutes(10);

    private readonly ILibraryManager _libraryManager;
    private readonly IServerConfigurationManager _configurationManager;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IMemoryCache _cache;
    private readonly ILogger<ArrController> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="ArrController"/> class.
    /// </summary>
    /// <param name="libraryManager">Instance of the <see cref="ILibraryManager"/> interface.</param>
    /// <param name="configurationManager">Instance of the <see cref="IServerConfigurationManager"/> interface.</param>
    /// <param name="httpClientFactory">Instance of the <see cref="IHttpClientFactory"/> interface.</param>
    /// <param name="cache">Instance of the <see cref="IMemoryCache"/> interface.</param>
    /// <param name="logger">Instance of the <see cref="ILogger{ArrController}"/> interface.</param>
    public ArrController(
        ILibraryManager libraryManager,
        IServerConfigurationManager configurationManager,
        IHttpClientFactory httpClientFactory,
        IMemoryCache cache,
        ILogger<ArrController> logger)
    {
        _libraryManager = libraryManager;
        _configurationManager = configurationManager;
        _httpClientFactory = httpClientFactory;
        _cache = cache;
        _logger = logger;
    }

    /// <summary>
    /// Gets what Sonarr and Radarr are downloading and waiting for.
    /// </summary>
    /// <param name="cancellationToken">The request was cancelled.</param>
    /// <response code="200">The overview; not enabled when nothing is set up.</response>
    /// <returns>The downloads and what is coming.</returns>
    [HttpGet("Overview")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<ArrOverviewDto>> GetOverview(CancellationToken cancellationToken)
    {
        var services = Services();
        if (services.Count == 0)
        {
            return new ArrOverviewDto();
        }

        var start = DateTime.UtcNow.Date;
        var window = $"start={start:yyyy-MM-dd}&end={start.AddDays(14):yyyy-MM-dd}";
        var queues = services.Select(s => Get(s, "queue?pageSize=50&includeMovie=true&includeSeries=true&includeEpisode=true", cancellationToken)).ToArray();
        var calendars = services.Select(s => Get(s, $"calendar?{window}&includeSeries=true", cancellationToken)).ToArray();
        await Task.WhenAll(queues.Concat(calendars)).ConfigureAwait(false);

        var overview = new ArrOverviewDto { Enabled = true };
        var unreachable = new List<string>();
        var queue = new List<ArrQueueItemDto>();
        var upcoming = new List<ArrUpcomingDto>();
        for (var i = 0; i < services.Count; i++)
        {
            var (name, _, _) = services[i];
            var queueBody = await queues[i].ConfigureAwait(false);
            var calendarBody = await calendars[i].ConfigureAwait(false);
            if (queueBody is null && calendarBody is null)
            {
                unreachable.Add(name);
                continue;
            }

            queue.AddRange(ArrHelper.ParseQueue(queueBody ?? string.Empty, name));
            upcoming.AddRange(ArrHelper.ParseUpcoming(calendarBody ?? string.Empty, name));
        }

        overview.Unreachable = unreachable;
        overview.Queue = queue;
        overview.Upcoming = [.. upcoming.OrderBy(u => u.Date)];
        return overview;
    }

    /// <summary>
    /// Gets the pages of a movie in Radarr and a series in Sonarr.
    /// </summary>
    /// <param name="itemId">The item.</param>
    /// <param name="cancellationToken">The request was cancelled.</param>
    /// <response code="200">The links, each missing when the service does not have the title.</response>
    /// <response code="404">Item not found.</response>
    /// <returns>The links.</returns>
    [HttpGet("Links/{itemId}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ArrLinksDto>> GetLinks([FromRoute] Guid itemId, CancellationToken cancellationToken)
    {
        var item = _libraryManager.GetItemById<BaseItem>(itemId);
        if (item is null)
        {
            return NotFound();
        }

        var links = new ArrLinksDto();
        var services = Services();
        if (item is Movie && services.FirstOrDefault(s => s.Name == "Radarr") is { Name: not null } radarr
            && item.ProviderIds.TryGetValue("Tmdb", out var tmdb) && tmdb.All(char.IsAsciiDigit) && tmdb.Length > 0)
        {
            links.Radarr = await Cached($"arr-radarr-{tmdb}", async () =>
            {
                var body = await Get(radarr, $"movie?tmdbId={tmdb}", cancellationToken).ConfigureAwait(false);
                return body is not null && ArrHelper.HasMovie(body) ? $"{radarr.Address}/movie/{tmdb}" : null;
            }).ConfigureAwait(false);
        }
        else if (item is Series && services.FirstOrDefault(s => s.Name == "Sonarr") is { Name: not null } sonarr
            && item.ProviderIds.TryGetValue("Tvdb", out var tvdb) && tvdb.All(char.IsAsciiDigit) && tvdb.Length > 0)
        {
            links.Sonarr = await Cached($"arr-sonarr-{tvdb}", async () =>
            {
                var body = await Get(sonarr, $"series?tvdbId={tvdb}", cancellationToken).ConfigureAwait(false);
                return body is not null && ArrHelper.ReadSeriesSlug(body) is { } slug ? $"{sonarr.Address}/series/{slug}" : null;
            }).ConfigureAwait(false);
        }

        return links;
    }

    // The services that are set up, when the feature is on.
    private List<(string Name, string Address, string Key)> Services()
    {
        var config = _configurationManager.Configuration;
        var services = new List<(string, string, string)>();
        if (!config.ArrEnabled)
        {
            return services;
        }

        if (SeerrHelper.NormalizeAddress(config.SonarrUrl) is { } sonarr && !string.IsNullOrWhiteSpace(config.SonarrApiKey))
        {
            services.Add(("Sonarr", sonarr, config.SonarrApiKey.Trim()));
        }

        if (SeerrHelper.NormalizeAddress(config.RadarrUrl) is { } radarr && !string.IsNullOrWhiteSpace(config.RadarrApiKey))
        {
            services.Add(("Radarr", radarr, config.RadarrApiKey.Trim()));
        }

        return services;
    }

    private async Task<string?> Cached(string key, Func<Task<string?>> load)
    {
        if (_cache.TryGetValue(key, out string? cached))
        {
            return cached;
        }

        var value = await load().ConfigureAwait(false);
        _cache.Set(key, value, _linkCache);
        return value;
    }

    private async Task<string?> Get((string Name, string Address, string Key) service, string path, CancellationToken cancellationToken)
    {
        try
        {
            using var client = _httpClientFactory.CreateClient(NamedClient.Default);
            client.Timeout = TimeSpan.FromSeconds(10);
            using var message = new HttpRequestMessage(HttpMethod.Get, $"{service.Address}/api/v3/{path}");
            message.Headers.Add("X-Api-Key", service.Key);
            using var response = await client.SendAsync(message, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                // The key is never logged, only what came back.
                _logger.LogWarning("{Service} answered {Status} to {Path}", service.Name, (int)response.StatusCode, path.Split('?')[0]);
                return null;
            }

            return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when ((ex is HttpRequestException or TaskCanceledException or UriFormatException) && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("{Service} could not be reached: {Message}", service.Name, ex.Message);
            return null;
        }
    }
}
