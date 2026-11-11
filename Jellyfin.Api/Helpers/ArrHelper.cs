using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Jellyfin.Api.Models.ArrDtos;

namespace Jellyfin.Api.Helpers;

/// <summary>
/// Reads what Sonarr and Radarr (API v3) answer with, apart from the controller so it can be tested without a network.
/// </summary>
public static class ArrHelper
{
    /// <summary>The most downloads and upcoming titles passed on, each.</summary>
    public const int MaxEntries = 50;

    /// <summary>
    /// Reads the download queue.
    /// </summary>
    /// <param name="json">The answer of /api/v3/queue.</param>
    /// <param name="service">Sonarr or Radarr.</param>
    /// <returns>The downloads, none when the answer is not understood.</returns>
    public static IReadOnlyList<ArrQueueItemDto> ParseQueue(string json, string service)
    {
        var result = new List<ArrQueueItemDto>();
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("records", out var records)
                || records.ValueKind != JsonValueKind.Array)
            {
                return result;
            }

            foreach (var record in records.EnumerateArray().Where(r => r.ValueKind == JsonValueKind.Object).Take(MaxEntries))
            {
                var size = GetDouble(record, "size");
                var left = GetDouble(record, "sizeleft");
                var progress = size > 0 ? (int)Math.Clamp(Math.Round((size - left) / size * 100), 0, 100) : 0;
                var warning = GetString(record, "trackedDownloadStatus");

                result.Add(new ArrQueueItemDto
                {
                    Service = service,
                    Title = Describe(record, GetString(record, "title")),
                    Status = GetString(record, "status") ?? string.Empty,
                    Progress = progress,
                    TimeLeft = GetString(record, "timeleft"),
                    Problem = warning is "warning" or "error"
                });
            }
        }
        catch (JsonException)
        {
            // Not what the service should answer with; treated as nothing.
        }

        return result;
    }

    /// <summary>
    /// Reads the calendar, leaving out what is already downloaded.
    /// </summary>
    /// <param name="json">The answer of /api/v3/calendar.</param>
    /// <param name="service">Sonarr or Radarr.</param>
    /// <returns>What is coming.</returns>
    public static IReadOnlyList<ArrUpcomingDto> ParseUpcoming(string json, string service)
    {
        var result = new List<ArrUpcomingDto>();
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return result;
            }

            foreach (var entry in document.RootElement.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object))
            {
                if (entry.TryGetProperty("hasFile", out var hasFile) && hasFile.ValueKind == JsonValueKind.True)
                {
                    continue;
                }

                // Episodes air on a date; movies have up to three, the digital one being what a library waits for.
                var date = service == "Sonarr"
                    ? GetDate(entry, "airDateUtc")
                    : GetDate(entry, "digitalRelease") ?? GetDate(entry, "physicalRelease") ?? GetDate(entry, "inCinemas");
                if (date is null)
                {
                    continue;
                }

                result.Add(new ArrUpcomingDto { Service = service, Title = Describe(entry, GetString(entry, "title")), Date = date.Value });
            }
        }
        catch (JsonException)
        {
            // Not what the service should answer with; treated as nothing.
        }

        return [.. result.OrderBy(e => e.Date).Take(MaxEntries)];
    }

    /// <summary>
    /// Reads the url-safe name Sonarr uses in the address of a series.
    /// </summary>
    /// <param name="json">The answer of /api/v3/series?tvdbId=.</param>
    /// <returns>The slug, or null when Sonarr does not have the series.</returns>
    public static string? ReadSeriesSlug(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind == JsonValueKind.Array
                && document.RootElement.GetArrayLength() > 0
                && document.RootElement[0].ValueKind == JsonValueKind.Object
                && GetString(document.RootElement[0], "titleSlug") is { Length: > 0 and < 200 } slug
                && slug.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            {
                return slug;
            }
        }
        catch (JsonException)
        {
            // Treated as not found.
        }

        return null;
    }

    /// <summary>
    /// Whether Radarr's answer to /api/v3/movie?tmdbId= has the movie.
    /// </summary>
    /// <param name="json">The answer.</param>
    /// <returns>True when there is at least one movie.</returns>
    public static bool HasMovie(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Array && document.RootElement.GetArrayLength() > 0;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    // "Show S01E02" for episodes, "Movie (2020)" for movies, whatever the service calls it otherwise.
    private static string Describe(JsonElement entry, string? fallback)
    {
        if (entry.TryGetProperty("series", out var series) && series.ValueKind == JsonValueKind.Object && GetString(series, "title") is { } show)
        {
            var season = GetInt(entry, "seasonNumber") ?? (entry.TryGetProperty("episode", out var ep) && ep.ValueKind == JsonValueKind.Object ? GetInt(ep, "seasonNumber") : null);
            var number = GetInt(entry, "episodeNumber") ?? (entry.TryGetProperty("episode", out var ep2) && ep2.ValueKind == JsonValueKind.Object ? GetInt(ep2, "episodeNumber") : null);
            return season is not null && number is not null
                ? string.Create(CultureInfo.InvariantCulture, $"{show} S{season:00}E{number:00}")
                : show;
        }

        if (entry.TryGetProperty("movie", out var movie) && movie.ValueKind == JsonValueKind.Object && GetString(movie, "title") is { } name)
        {
            return GetInt(movie, "year") is > 0 and var year ? string.Create(CultureInfo.InvariantCulture, $"{name} ({year})") : name;
        }

        var title = fallback ?? string.Empty;
        return GetInt(entry, "year") is > 0 and var y && title.Length > 0 ? string.Create(CultureInfo.InvariantCulture, $"{title} ({y})") : title;
    }

    private static string? GetString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static double GetDouble(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) ? number : 0;

    private static int? GetInt(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;

    private static DateTime? GetDate(JsonElement element, string name)
        => GetString(element, name) is { } text && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var date) ? date : null;
}
