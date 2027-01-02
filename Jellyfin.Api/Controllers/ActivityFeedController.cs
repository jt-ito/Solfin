using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jellyfin.Api.Extensions;
using Jellyfin.Api.Helpers;
using Jellyfin.Api.Models.ActivityFeedDtos;
using Jellyfin.Data;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Querying;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Api.Controllers;

/// <summary>
/// What the people of the household recently watched. Off until an administrator switches it on, and every user can
/// choose not to be in it. Only what the viewer is allowed to see is listed.
/// </summary>
[Route("")]
[Authorize]
public class ActivityFeedController : BaseJellyfinApiController
{
    private readonly IUserManager _userManager;
    private readonly ILibraryManager _libraryManager;
    private readonly IUserDataManager _userDataManager;
    private readonly IServerConfigurationManager _configurationManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="ActivityFeedController"/> class.
    /// </summary>
    /// <param name="userManager">Instance of the <see cref="IUserManager"/> interface.</param>
    /// <param name="libraryManager">Instance of the <see cref="ILibraryManager"/> interface.</param>
    /// <param name="userDataManager">Instance of the <see cref="IUserDataManager"/> interface.</param>
    /// <param name="configurationManager">Instance of the <see cref="IServerConfigurationManager"/> interface.</param>
    public ActivityFeedController(
        IUserManager userManager,
        ILibraryManager libraryManager,
        IUserDataManager userDataManager,
        IServerConfigurationManager configurationManager)
    {
        _userManager = userManager;
        _libraryManager = libraryManager;
        _userDataManager = userDataManager;
        _configurationManager = configurationManager;
    }

    /// <summary>
    /// Gets the recent activity. The list is empty when the feed is switched off.
    /// </summary>
    /// <response code="200">The feed.</response>
    /// <response code="404">User not found.</response>
    /// <returns>Whether the feed is on, whether the user shares, and the entries.</returns>
    [HttpGet("Activity/Recent")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<ActivityFeedDto> GetRecentActivity()
    {
        var viewer = _userManager.GetUserById(User.GetUserId());
        if (viewer is null)
        {
            return NotFound();
        }

        var feed = new ActivityFeedDto
        {
            Enabled = _configurationManager.Configuration.ActivityFeedEnabled,
            Sharing = Shares(viewer)
        };

        if (!feed.Enabled)
        {
            return feed;
        }

        var hidden = viewer.GetPreferenceValues<Guid>(PreferenceKind.HiddenContent);
        var entries = new List<ActivityEntryDto>();

        foreach (var user in _userManager.GetUsers())
        {
            // People always see their own; others only when the person is an enabled user who shares.
            var isViewer = user.Id.Equals(viewer.Id);
            if (!isViewer && (user.HasPermission(PermissionKind.IsDisabled) || !Shares(user)))
            {
                continue;
            }

            entries.AddRange(GetWatched(user, viewer, hidden));
        }

        feed.Entries = ActivityFeedHelper.Merge(entries);
        return feed;
    }

    /// <summary>
    /// Chooses whether what the user watches shows in the feed of the others.
    /// </summary>
    /// <param name="share">True to show it, false to keep it out.</param>
    /// <response code="204">Saved.</response>
    /// <response code="404">User not found.</response>
    /// <returns>A <see cref="NoContentResult"/>.</returns>
    [HttpPost("Activity/Sharing")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> SetSharing([FromQuery] bool share)
    {
        var saved = await _userManager.ChangeUserAsync(
            User.GetUserId(),
            user =>
            {
                user.SetPreference(PreferenceKind.HideActivity, share ? Array.Empty<string>() : ["true"]);
                return true;
            }).ConfigureAwait(false);
        return saved ? NoContent() : NotFound();
    }

    private static bool Shares(User user) => user.GetPreference(PreferenceKind.HideActivity).Length == 0;

    private IEnumerable<ActivityEntryDto> GetWatched(User user, User viewer, Guid[] hidden)
    {
        var items = _libraryManager.GetItemList(new InternalItemsQuery(user)
        {
            IsPlayed = true,
            OrderBy = [(ItemSortBy.DatePlayed, SortOrder.Descending)],
            Limit = ActivityFeedHelper.PerUser,
            Recursive = true,
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Episode],
            IsVirtualItem = false,
            DtoOptions = new DtoOptions(false)
        });

        // What is in someone's private libraries is never shown to the others, even while they have them open.
        var privateIds = user.Id.Equals(viewer.Id) ? [] : PrivateLibraryAccess.GetPrivateLibraryIds(user);

        foreach (var item in items)
        {
            var episode = item as Episode;
            var playedAt = _userDataManager.GetUserData(user, item)?.LastPlayedDate;

            // What the viewer may not see, or has hidden, stays out.
            if (playedAt is null
                || !item.IsVisible(viewer)
                || (privateIds.Length > 0 && item.GetAncestorIds().Any(privateIds.Contains))
                || hidden.Contains(item.Id)
                || (episode is not null && (hidden.Contains(episode.SeriesId) || hidden.Contains(episode.SeasonId))))
            {
                continue;
            }

            yield return new ActivityEntryDto
            {
                UserId = user.Id,
                UserName = user.Username,
                ItemId = item.Id,
                ItemName = item.Name,
                ItemType = episode is null ? "Movie" : "Episode",
                SeriesId = episode?.SeriesId,
                SeriesName = episode?.SeriesName,
                SeasonNumber = episode?.ParentIndexNumber,
                EpisodeNumber = episode?.IndexNumber,
                PlayedAt = playedAt.Value
            };
        }
    }
}
