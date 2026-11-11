using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Api.Extensions;
using Jellyfin.Api.Helpers;
using Jellyfin.Api.Models.TmdbExtrasDtos;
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
/// Where a title can be watched elsewhere, and what people wrote about it, both from TMDb.
/// The API key stays on the server.
/// </summary>
[Route("")]
[Authorize]
public class TmdbExtrasController : BaseJellyfinApiController
{
    private static readonly TimeSpan _found = TimeSpan.FromHours(12);
    private static readonly TimeSpan _failed = TimeSpan.FromMinutes(10);

    private readonly ILibraryManager _libraryManager;
    private readonly IServerConfigurationManager _configurationManager;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IMemoryCache _cache;
    private readonly ILogger<TmdbExtrasController> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="TmdbExtrasController"/> class.
    /// </summary>
    /// <param name="libraryManager">Instance of the <see cref="ILibraryManager"/> interface.</param>
    /// <param name="configurationManager">Instance of the <see cref="IServerConfigurationManager"/> interface.</param>
    /// <param name="httpClientFactory">Instance of the <see cref="IHttpClientFactory"/> interface.</param>
    /// <param name="cache">Instance of the <see cref="IMemoryCache"/> interface.</param>
    /// <param name="logger">Instance of the <see cref="ILogger{TmdbExtrasController}"/> interface.</param>
    public TmdbExtrasController(
        ILibraryManager libraryManager,
        IServerConfigurationManager configurationManager,
        IHttpClientFactory httpClientFactory,
        IMemoryCache cache,
        ILogger<TmdbExtrasController> logger)
    {
        _libraryManager = libraryManager;
        _configurationManager = configurationManager;
        _httpClientFactory = httpClientFactory;
        _cache = cache;
        _logger = logger;
    }

    /// <summary>
    /// Gets where a movie or series can be watched. Nothing (204) when the feature is off or TMDb knows no service.
    /// </summary>
    /// <param name="itemId">The item.</param>
    /// <param name="country">Two letter country code; the server's metadata country when left out.</param>
    /// <param name="cancellationToken">The request was cancelled.</param>
    /// <response code="200">The services.</response>
    /// <response code="204">Nothing to show.</response>
    /// <response code="404">Item not found.</response>
    /// <returns>Where it can be watched.</returns>
    [HttpGet("Items/{itemId}/Elsewhere")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ElsewhereDto>> GetElsewhere([FromRoute] Guid itemId, [FromQuery] string? country, CancellationToken cancellationToken)
    {
        var item = _libraryManager.GetItemById<BaseItem>(itemId, User.GetUserId());
        if (item is null)
        {
            return NotFound();
        }

        var config = _configurationManager.Configuration;
        var code = TmdbExtrasHelper.NormalizeCountry(country) ?? TmdbExtrasHelper.NormalizeCountry(config.MetadataCountryCode) ?? "US";
        var path = TmdbPath(item, config.ElsewhereEnabled, "watch/providers");
        if (path is null)
        {
            return NoContent();
        }

        var result = await Cached($"{path}|{code}", path, body => TmdbExtrasHelper.ParseProviders(body, code), cancellationToken).ConfigureAwait(false);

        return result is null ? NoContent() : Ok(result);
    }

    /// <summary>
    /// Gets reviews of a movie or series from TMDb. Empty when the feature is off.
    /// </summary>
    /// <param name="itemId">The item.</param>
    /// <param name="cancellationToken">The request was cancelled.</param>
    /// <response code="200">The reviews, possibly none.</response>
    /// <response code="404">Item not found.</response>
    /// <returns>What people wrote.</returns>
    [HttpGet("Items/{itemId}/Reviews")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<ReviewDto>>> GetReviews([FromRoute] Guid itemId, CancellationToken cancellationToken)
    {
        var item = _libraryManager.GetItemById<BaseItem>(itemId, User.GetUserId());
        if (item is null)
        {
            return NotFound();
        }

        var config = _configurationManager.Configuration;
        var path = TmdbPath(item, config.TmdbReviewsEnabled, "reviews");
        if (path is null)
        {
            return Array.Empty<ReviewDto>();
        }

        var result = await Cached(path, path, TmdbExtrasHelper.ParseReviews, cancellationToken).ConfigureAwait(false);
        return Ok(result ?? Array.Empty<ReviewDto>());
    }

    // The TMDb path for the item, or null when the feature is off, there is no key or the item has no TMDb id.
    private string? TmdbPath(BaseItem item, bool enabled, string what)
    {
        if (!enabled
            || string.IsNullOrWhiteSpace(_configurationManager.Configuration.TmdbApiKey)
            || (item is not Movie && item is not Series))
        {
            return null;
        }

        return TmdbExtrasHelper.BuildPath(item is Series, item.ProviderIds.TryGetValue("Tmdb", out var id) ? id : null, what);
    }

    // Answers are kept for a while; a failure is kept briefly so a broken key or outage is not hammered.
    private async Task<T?> Cached<T>(string key, string path, Func<string, T?> parse, CancellationToken cancellationToken)
        where T : class
    {
        if (_cache.TryGetValue(key, out T? cached))
        {
            return cached;
        }

        var body = await Fetch(path, _configurationManager.Configuration.TmdbApiKey.Trim(), cancellationToken).ConfigureAwait(false);
        var value = body is null ? null : parse(body);
        _cache.Set(key, value, body is null ? _failed : _found);
        return value;
    }

    private async Task<string?> Fetch(string path, string apiKey, CancellationToken cancellationToken)
    {
        var baseAddress = Environment.GetEnvironmentVariable("TORIDAME_TMDB_URL") ?? "https://api.themoviedb.org/3";

        try
        {
            using var client = _httpClientFactory.CreateClient(NamedClient.Default);
            client.Timeout = TimeSpan.FromSeconds(10);
            using var response = await client
                .GetAsync(new Uri($"{baseAddress}/{path}?api_key={Uri.EscapeDataString(apiKey)}"), cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                // The key is never logged, only what came back.
                _logger.LogWarning("TMDb answered {Status} for {Path}", (int)response.StatusCode, path);
                return null;
            }

            return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when ((ex is HttpRequestException or TaskCanceledException or UriFormatException) && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("TMDb could not be reached for {Path}: {Message}", path, ex.Message);
            return null;
        }
    }
}
