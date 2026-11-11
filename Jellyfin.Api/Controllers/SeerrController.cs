using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Api.Extensions;
using Jellyfin.Api.Helpers;
using Jellyfin.Api.Models.SeerrDtos;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller.Configuration;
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
    private readonly ILogger<SeerrController> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="SeerrController"/> class.
    /// </summary>
    /// <param name="configurationManager">Instance of the <see cref="IServerConfigurationManager"/> interface.</param>
    /// <param name="httpClientFactory">Instance of the <see cref="IHttpClientFactory"/> interface.</param>
    /// <param name="cache">Instance of the <see cref="IMemoryCache"/> interface.</param>
    /// <param name="logger">Instance of the <see cref="ILogger{SeerrController}"/> interface.</param>
    public SeerrController(
        IServerConfigurationManager configurationManager,
        IHttpClientFactory httpClientFactory,
        IMemoryCache cache,
        ILogger<SeerrController> logger)
    {
        _configurationManager = configurationManager;
        _httpClientFactory = httpClientFactory;
        _cache = cache;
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
        var body = SeerrHelper.BuildRequestBody(request.MediaType, request.TmdbId);
        if (body is null || !TryGetSettings(out var address, out var apiKey))
        {
            return BadRequest();
        }

        var (seerrUserId, notLinked) = await FindSeerrUser(address, apiKey, User.GetUserId(), cancellationToken).ConfigureAwait(false);
        if (seerrUserId is null)
        {
            // Only a user Seerr really does not know is "not linked"; a wrong key or an unreachable Seerr is a failure.
            return new SeerrRequestResultDto { Result = notLinked ? "NotLinked" : "Failed" };
        }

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

    private bool TryGetSettings(out string address, out string apiKey)
    {
        var config = _configurationManager.Configuration;
        address = SeerrHelper.NormalizeAddress(config.SeerrUrl) ?? string.Empty;
        apiKey = config.SeerrApiKey?.Trim() ?? string.Empty;
        return config.SeerrEnabled && address.Length > 0 && apiKey.Length > 0;
    }

    // Seerr keeps its own list of users; the Jellyfin ones are matched by their Jellyfin id.
    private async Task<(string? Id, bool NotLinked)> FindSeerrUser(string address, string apiKey, Guid jellyfinUserId, CancellationToken cancellationToken)
    {
        var cacheKey = $"seerr-user-{jellyfinUserId}";
        if (_cache.TryGetValue(cacheKey, out string? known) && known is not null)
        {
            return (known, false);
        }

        var response = await Send(HttpMethod.Get, $"{address}/api/v1/user/jellyfin/{jellyfinUserId:N}", apiKey, null, null, cancellationToken).ConfigureAwait(false);
        if (response is not { Status: HttpStatusCode.OK })
        {
            return (null, response is { Status: HttpStatusCode.NotFound });
        }

        try
        {
            using var document = JsonDocument.Parse(response.Body);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("id", out var id)
                && id.TryGetInt32(out var value))
            {
                var seerrId = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                _cache.Set(cacheKey, seerrId, _userCache);
                return (seerrId, false);
            }
        }
        catch (JsonException)
        {
            // Not what Seerr should answer with; treated as unknown.
        }

        return (null, false);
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
