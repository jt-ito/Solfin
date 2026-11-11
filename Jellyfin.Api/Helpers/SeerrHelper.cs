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
    /// Picks the movies and series out of a search answer. People and broken answers are left out.
    /// </summary>
    /// <param name="json">What Seerr answered.</param>
    /// <returns>The titles, in Seerr's order.</returns>
    public static IReadOnlyList<SeerrResultDto> ParseSearch(string json)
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

                var type = ReadString(entry, "mediaType");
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
    /// Builds the body that asks Seerr for a title. A series is asked for with all its seasons.
    /// </summary>
    /// <param name="mediaType">movie or tv.</param>
    /// <param name="tmdbId">The TMDb id.</param>
    /// <returns>The JSON body, or null when the request makes no sense.</returns>
    public static string? BuildRequestBody(string? mediaType, int tmdbId)
    {
        if (tmdbId <= 0 || (mediaType != "movie" && mediaType != "tv"))
        {
            return null;
        }

        return mediaType == "tv"
            ? JsonSerializer.Serialize(new { mediaType, mediaId = tmdbId, seasons = "all" })
            : JsonSerializer.Serialize(new { mediaType, mediaId = tmdbId });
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
