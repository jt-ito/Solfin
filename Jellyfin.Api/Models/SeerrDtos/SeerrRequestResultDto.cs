namespace Jellyfin.Api.Models.SeerrDtos;

/// <summary>
/// How a request went.
/// </summary>
public class SeerrRequestResultDto
{
    /// <summary>
    /// Gets or sets the outcome: Requested, AlreadyRequested, NotLinked, NotAllowed or Failed.
    /// </summary>
    public string Result { get; set; } = string.Empty;
}
