using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Jellyfin.Api.Models.ExternalRatingDtos;

namespace Jellyfin.Api.Helpers;

/// <summary>
/// Reads what MDBList answers with. Kept apart from the controller so it can be tested without a network.
/// </summary>
public static class MdbListHelper
{
    /// <summary>
    /// The sites that are passed on. Anything else MDBList might add is left out, so the page stays predictable.
    /// </summary>
    public static readonly string[] KnownSources =
    [
        "imdb", "tmdb", "trakt", "letterboxd", "tomatoes", "popcorn", "audience", "tomatoesaudience", "metacritic", "metacriticuser", "rogerebert", "mal", "myanimelist"
    ];

    /// <summary>
    /// Builds the address to ask for one item, or null if the item has no id MDBList understands.
    /// </summary>
    /// <param name="isSeries">Whether the item is a series (otherwise a movie).</param>
    /// <param name="imdbId">The IMDb id, like tt0111161.</param>
    /// <param name="tmdbId">The TMDb id.</param>
    /// <returns>The path after the host, without the API key.</returns>
    public static string? BuildPath(bool isSeries, string? imdbId, string? tmdbId)
    {
        var kind = isSeries ? "show" : "movie";

        if (!string.IsNullOrWhiteSpace(imdbId) && imdbId.StartsWith("tt", StringComparison.Ordinal) && imdbId.All(char.IsAsciiLetterOrDigit))
        {
            return $"imdb/{kind}/{imdbId}/";
        }

        if (!string.IsNullOrWhiteSpace(tmdbId) && tmdbId.All(char.IsAsciiDigit))
        {
            return $"tmdb/{kind}/{tmdbId}/";
        }

        return null;
    }

    /// <summary>
    /// Picks the ratings out of the answer. A broken or unexpected answer gives an empty list.
    /// </summary>
    /// <param name="json">The body MDBList answered with.</param>
    /// <returns>The ratings that have a value.</returns>
    public static IReadOnlyList<ExternalRatingDto> ParseRatings(string json)
    {
        var result = new List<ExternalRatingDto>();

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("ratings", out var ratings)
                || ratings.ValueKind != JsonValueKind.Array)
            {
                return result;
            }

            foreach (var entry in ratings.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object
                    || !entry.TryGetProperty("source", out var source)
                    || source.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                var name = source.GetString()!.ToLowerInvariant();
                var value = ReadNumber(entry, "value");
                var score = ReadNumber(entry, "score");
                if (!KnownSources.Contains(name) || (value is null && score is null) || result.Any(r => r.Source == name))
                {
                    continue;
                }

                var votes = ReadNumber(entry, "votes");
                result.Add(new ExternalRatingDto
                {
                    Source = name,
                    Value = value,
                    Score = score,
                    Votes = votes is null ? null : (int)Math.Clamp(votes.Value, 0, int.MaxValue)
                });
            }
        }
        catch (JsonException)
        {
            result.Clear();
        }

        return result;
    }

    private static double? ReadNumber(JsonElement entry, string name)
        => entry.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.Number && element.TryGetDouble(out var number)
            ? number
            : null;
}
