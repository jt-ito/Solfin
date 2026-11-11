using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Jellyfin.Api.Models.TmdbExtrasDtos;

namespace Jellyfin.Api.Helpers;

/// <summary>
/// Builds TMDb addresses and reads what TMDb answers with, apart from the controller so it can be tested without a network.
/// </summary>
public static class TmdbExtrasHelper
{
    /// <summary>The most reviews passed on.</summary>
    public const int MaxReviews = 10;

    /// <summary>The longest review text passed on.</summary>
    public const int MaxReviewLength = 1500;

    /// <summary>
    /// Builds the path (after /3/) for watch providers or reviews, or null when the id is not a TMDb id.
    /// </summary>
    /// <param name="isSeries">Whether the item is a series (otherwise a movie).</param>
    /// <param name="tmdbId">The TMDb id.</param>
    /// <param name="what">Either "watch/providers" or "reviews".</param>
    /// <returns>The path, without the API key.</returns>
    public static string? BuildPath(bool isSeries, string? tmdbId, string what)
        => !string.IsNullOrWhiteSpace(tmdbId) && tmdbId.All(char.IsAsciiDigit) && what is "watch/providers" or "reviews"
            ? $"{(isSeries ? "tv" : "movie")}/{tmdbId}/{what}"
            : null;

    /// <summary>
    /// Makes a two letter upper case country code, or null if the text is not one.
    /// </summary>
    /// <param name="country">The text.</param>
    /// <returns>The code.</returns>
    public static string? NormalizeCountry(string? country)
        => country is { Length: 2 } && country.All(char.IsAsciiLetter) ? country.ToUpperInvariant() : null;

    /// <summary>
    /// Reads the watch providers of one country; null when TMDb knows none there.
    /// </summary>
    /// <param name="json">TMDb's answer.</param>
    /// <param name="country">The country code.</param>
    /// <returns>The services, or null.</returns>
    public static ElsewhereDto? ParseProviders(string json, string country)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("results", out var results)
                || results.ValueKind != JsonValueKind.Object
                || !results.TryGetProperty(country, out var entry)
                || entry.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var link = GetString(entry, "link");
            var dto = new ElsewhereDto
            {
                Country = country,
                Link = IsTmdbPage(link) ? link : null,
                Stream = Providers(entry, "flatrate"),
                Free = [.. Providers(entry, "free"), .. Providers(entry, "ads")],
                Rent = Providers(entry, "rent"),
                Buy = Providers(entry, "buy")
            };

            return dto.Stream.Count + dto.Free.Count + dto.Rent.Count + dto.Buy.Count == 0 ? null : dto;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Reads the reviews in the order TMDb sends them, shortened. The text is plain; the page must not treat it as markup.
    /// </summary>
    /// <param name="json">TMDb's answer.</param>
    /// <returns>The reviews, none when the answer is not understood.</returns>
    public static IReadOnlyList<ReviewDto> ParseReviews(string json)
    {
        var reviews = new List<ReviewDto>();
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("results", out var results)
                || results.ValueKind != JsonValueKind.Array)
            {
                return reviews;
            }

            foreach (var item in results.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object || reviews.Count >= MaxReviews)
                {
                    continue;
                }

                var content = (GetString(item, "content") ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
                if (content.Length == 0)
                {
                    continue;
                }

                double? rating = null;
                if (item.TryGetProperty("author_details", out var details)
                    && details.ValueKind == JsonValueKind.Object
                    && details.TryGetProperty("rating", out var value)
                    && value.ValueKind == JsonValueKind.Number
                    && value.TryGetDouble(out var number)
                    && number is > 0 and <= 10)
                {
                    rating = number;
                }

                var url = GetString(item, "url");
                reviews.Add(new ReviewDto
                {
                    Author = Truncate(GetString(item, "author") ?? string.Empty, 80),
                    Rating = rating,
                    Content = Truncate(content, MaxReviewLength),
                    Date = GetString(item, "created_at") is { Length: >= 10 } created ? created[..10] : null,
                    Url = IsTmdbPage(url) ? url : null
                });
            }
        }
        catch (JsonException)
        {
            // Not what TMDb should answer with; treated as no reviews.
        }

        return reviews;
    }

    private static IReadOnlyList<ElsewhereProviderDto> Providers(JsonElement entry, string kind)
    {
        if (!entry.TryGetProperty(kind, out var list) || list.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return
        [
            .. list.EnumerateArray()
                .Where(p => p.ValueKind == JsonValueKind.Object && !string.IsNullOrWhiteSpace(GetString(p, "provider_name")))
                .Select(p => new ElsewhereProviderDto { Name = GetString(p, "provider_name")!, LogoPath = SafeLogo(GetString(p, "logo_path")) })
                .DistinctBy(p => p.Name)
        ];
    }

    // Only a plain image path is passed on, as it is glued onto TMDb's image address in the browser.
    private static string? SafeLogo(string? path)
        => path is { Length: > 1 and < 100 } && path[0] == '/' && path.Skip(1).All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-')
            ? path
            : null;

    // Links are only passed on when they really lead to TMDb.
    private static bool IsTmdbPage(string? url)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.Host is "www.themoviedb.org" or "themoviedb.org";

    private static string? GetString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string Truncate(string text, int length)
        => text.Length <= length ? text : text[..length].TrimEnd() + "...";
}
