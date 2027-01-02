using System;

namespace Jellyfin.Api.Models.SeerrDtos;

/// <summary>
/// A crew member for a movie or series from Seerr.
/// </summary>
public class SeerrCrewDto
{
    /// <summary>
    /// Gets or sets the person's name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the crew job (e.g. Director, Writer).
    /// </summary>
    public string Job { get; set; } = string.Empty;
}

/// <summary>
/// A cast member for a movie or series from Seerr.
/// </summary>
public class SeerrCastDto
{
    /// <summary>
    /// Gets or sets the actor's name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the character played.
    /// </summary>
    public string? Character { get; set; }

    /// <summary>
    /// Gets or sets the TMDb profile image path.
    /// </summary>
    public string? ProfilePath { get; set; }
}

/// <summary>
/// Full details of a movie or series from Seerr.
/// </summary>
public class SeerrDetailsDto
{
    /// <summary>
    /// Gets or sets a value indicating whether Seerr is switched on and set up.
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Gets or sets the media type: "movie" or "tv".
    /// </summary>
    public string MediaType { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the TMDb id.
    /// </summary>
    public int TmdbId { get; set; }

    /// <summary>
    /// Gets or sets the title.
    /// </summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the release year.
    /// </summary>
    public string? Year { get; set; }

    /// <summary>
    /// Gets or sets the tagline.
    /// </summary>
    public string? Tagline { get; set; }

    /// <summary>
    /// Gets or sets the overview.
    /// </summary>
    public string? Overview { get; set; }

    /// <summary>
    /// Gets or sets the poster path.
    /// </summary>
    public string? PosterPath { get; set; }

    /// <summary>
    /// Gets or sets the backdrop path.
    /// </summary>
    public string? BackdropPath { get; set; }

    /// <summary>
    /// Gets or sets the Seerr availability status: Available, Partial, or Requested.
    /// </summary>
    public string? Status { get; set; }

    /// <summary>
    /// Gets or sets the Seerr 4K availability status: Available, Partial, or Requested.
    /// </summary>
    public string? Status4k { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether Seerr has a 4K server configured for this media type.
    /// </summary>
    public bool Is4kEnabled { get; set; }

    /// <summary>
    /// Gets or sets the release status (e.g. Released, Returning Series).
    /// </summary>
    public string? ReleaseStatus { get; set; }

    /// <summary>
    /// Gets or sets the release or first air date.
    /// </summary>
    public string? ReleaseDate { get; set; }

    /// <summary>
    /// Gets or sets the runtime in minutes.
    /// </summary>
    public int? RuntimeMinutes { get; set; }

    /// <summary>
    /// Gets or sets the original language code or name.
    /// </summary>
    public string? OriginalLanguage { get; set; }

    /// <summary>
    /// Gets or sets the production budget.
    /// </summary>
    public long? Budget { get; set; }

    /// <summary>
    /// Gets or sets the TMDb vote average (0-10).
    /// </summary>
    public double? VoteAverage { get; set; }

    /// <summary>
    /// Gets or sets the Rotten Tomatoes critics score (0-100).
    /// </summary>
    public int? RtCriticsScore { get; set; }

    /// <summary>
    /// Gets or sets the Rotten Tomatoes audience score (0-100).
    /// </summary>
    public int? RtAudienceScore { get; set; }

    /// <summary>
    /// Gets or sets the IMDb rating string.
    /// </summary>
    public string? ImdbRating { get; set; }

    /// <summary>
    /// Gets or sets the genres.
    /// </summary>
    public string[] Genres { get; set; } = [];

    /// <summary>
    /// Gets or sets the keyword tags.
    /// </summary>
    public string[] Tags { get; set; } = [];

    /// <summary>
    /// Gets or sets the production studios or networks.
    /// </summary>
    public string[] Studios { get; set; } = [];

    /// <summary>
    /// Gets or sets the production countries.
    /// </summary>
    public string[] Countries { get; set; } = [];

    /// <summary>
    /// Gets or sets key crew members (Director, Writer, Producer, Editor).
    /// </summary>
    public SeerrCrewDto[] Crew { get; set; } = [];

    /// <summary>
    /// Gets or sets top cast members.
    /// </summary>
    public SeerrCastDto[] Cast { get; set; } = [];

    /// <summary>
    /// Gets or sets recommended titles from Seerr.
    /// </summary>
    public SeerrResultDto[] Recommendations { get; set; } = [];

    /// <summary>
    /// Gets or sets similar titles from Seerr.
    /// </summary>
    public SeerrResultDto[] Similar { get; set; } = [];

    /// <summary>
    /// Gets or sets the local Jellyfin item id when the title is available on this server.
    /// </summary>
    public Guid? JellyfinItemId { get; set; }
}
