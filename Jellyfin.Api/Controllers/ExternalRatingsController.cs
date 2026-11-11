using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Api.Extensions;
using Jellyfin.Api.Helpers;
using Jellyfin.Api.Models.ExternalRatingDtos;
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
/// Ratings from other sites (IMDb, Letterboxd, Rotten Tomatoes, ...), looked up through MDBList.
/// The API key stays on the server; other users only ever ask this server and never see the key.
/// </summary>
[Route("")]
[Authorize]
public class ExternalRatingsController : BaseJellyfinApiController
{
    private static readonly TimeSpan _found = TimeSpan.FromHours(24);
    private static readonly TimeSpan _failed = TimeSpan.FromMinutes(10);

    private readonly ILibraryManager _libraryManager;
    private readonly IServerConfigurationManager _configurationManager;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IMemoryCache _cache;
    private readonly ILogger<ExternalRatingsController> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="ExternalRatingsController"/> class.
    /// </summary>
    /// <param name="libraryManager">Instance of the <see cref="ILibraryManager"/> interface.</param>
    /// <param name="configurationManager">Instance of the <see cref="IServerConfigurationManager"/> interface.</param>
    /// <param name="httpClientFactory">Instance of the <see cref="IHttpClientFactory"/> interface.</param>
    /// <param name="cache">Instance of the <see cref="IMemoryCache"/> interface.</param>
    /// <param name="logger">Instance of the <see cref="ILogger{ExternalRatingsController}"/> interface.</param>
    public ExternalRatingsController(
        ILibraryManager libraryManager,
        IServerConfigurationManager configurationManager,
        IHttpClientFactory httpClientFactory,
        IMemoryCache cache,
        ILogger<ExternalRatingsController> logger)
    {
        _libraryManager = libraryManager;
        _configurationManager = configurationManager;
        _httpClientFactory = httpClientFactory;
        _cache = cache;
        _logger = logger;
    }

    /// <summary>
    /// Gets the ratings of a movie or series on other sites. Empty when the feature is off or the item has no usable id.
    /// </summary>
    /// <param name="itemId">The item.</param>
    /// <param name="cancellationToken">The request was cancelled.</param>
    /// <response code="200">The ratings, possibly none.</response>
    /// <response code="404">Item not found.</response>
    /// <returns>The ratings.</returns>
    [HttpGet("Items/{itemId}/ExternalRatings")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<ExternalRatingDto>>> GetExternalRatings([FromRoute] Guid itemId, CancellationToken cancellationToken)
    {
        // Looked up as the user, so an item they may not see is not found.
        var item = _libraryManager.GetItemById<BaseItem>(itemId, User.GetUserId());
        if (item is null)
        {
            return NotFound();
        }

        var config = _configurationManager.Configuration;
        var apiKey = config.MdbListApiKey?.Trim();
        if (!config.ExternalRatingsEnabled || string.IsNullOrEmpty(apiKey) || (item is not Movie && item is not Series))
        {
            return Array.Empty<ExternalRatingDto>();
        }

        var path = MdbListHelper.BuildPath(
            item is Series,
            ProviderId(item, "Imdb"),
            ProviderId(item, "Tmdb"));
        if (path is null)
        {
            return Array.Empty<ExternalRatingDto>();
        }

        if (_cache.TryGetValue(path, out IReadOnlyList<ExternalRatingDto>? cached) && cached is not null)
        {
            return Ok(cached);
        }

        var ratings = await Fetch(path, apiKey, cancellationToken).ConfigureAwait(false);
        _cache.Set(path, ratings ?? Array.Empty<ExternalRatingDto>(), ratings is null ? _failed : _found);
        return Ok(ratings ?? Array.Empty<ExternalRatingDto>());
    }

    private static string? ProviderId(BaseItem item, string name)
        => item.ProviderIds.TryGetValue(name, out var id) ? id : null;

    private async Task<IReadOnlyList<ExternalRatingDto>?> Fetch(string path, string apiKey, CancellationToken cancellationToken)
    {
        var baseAddress = Environment.GetEnvironmentVariable("TORIDAME_MDBLIST_URL") ?? "https://api.mdblist.com";

        try
        {
            using var client = _httpClientFactory.CreateClient(NamedClient.Default);
            client.Timeout = TimeSpan.FromSeconds(10);
            using var response = await client
                .GetAsync(new Uri($"{baseAddress}/{path}?apikey={Uri.EscapeDataString(apiKey)}"), cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                // The key is never logged, only what came back.
                _logger.LogWarning("MDBList answered {Status} for {Path}", (int)response.StatusCode, path);
                return null;
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return MdbListHelper.ParseRatings(body);
        }
        catch (Exception ex) when ((ex is HttpRequestException or TaskCanceledException or UriFormatException) && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("MDBList could not be reached for {Path}: {Message}", path, ex.Message);
            return null;
        }
    }
}
