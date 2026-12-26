using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jellyfin.Api.Extensions;
using Jellyfin.Api.Helpers;
using Jellyfin.Api.Models.CustomizationDtos;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Api.Controllers;

/// <summary>
/// What an administrator customized for everyone (menu links, pause screen), and each user's bookmarks in videos.
/// </summary>
[Route("")]
[Authorize]
public class CustomizationController : BaseJellyfinApiController
{
    private readonly IServerConfigurationManager _configurationManager;
    private readonly IUserManager _userManager;
    private readonly ILibraryManager _libraryManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="CustomizationController"/> class.
    /// </summary>
    /// <param name="configurationManager">Instance of the <see cref="IServerConfigurationManager"/> interface.</param>
    /// <param name="userManager">Instance of the <see cref="IUserManager"/> interface.</param>
    /// <param name="libraryManager">Instance of the <see cref="ILibraryManager"/> interface.</param>
    public CustomizationController(IServerConfigurationManager configurationManager, IUserManager userManager, ILibraryManager libraryManager)
    {
        _configurationManager = configurationManager;
        _userManager = userManager;
        _libraryManager = libraryManager;
    }

    /// <summary>
    /// Gets the menu links and the pause screen switch.
    /// </summary>
    /// <response code="200">The customization.</response>
    /// <returns>What was customized.</returns>
    [HttpGet("Customization")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<CustomizationDto> GetCustomization()
    {
        var config = _configurationManager.Configuration;
        return new CustomizationDto
        {
            MenuLinks = CustomizationHelper.ParseMenuLinks(config.CustomMenuLinks),
            PauseScreenEnabled = config.PauseScreenEnabled,
            SkipButton = new SkipButtonDto
            {
                HideSeconds = Math.Clamp(config.IntroDetectionOptions.ButtonHideSeconds, 0, 600),
                HideBeforeEndSeconds = Math.Clamp(config.IntroDetectionOptions.ButtonHideBeforeEndSeconds, 0, 600),
                AutoSkipIntros = config.IntroDetectionOptions.AutoSkipIntros,
                AutoSkipCredits = config.IntroDetectionOptions.AutoSkipCredits
            },
            Features = new Dictionary<string, bool>
            {
                ["accountSwitcher"] = config.AccountSwitcherEnabled,
                ["catchUp"] = config.CatchUpEnabled,
                ["randomButton"] = config.RandomButtonEnabled,
                ["bookmarks"] = config.BookmarksEnabled,
                ["hiddenContent"] = config.HiddenContentEnabled,
                ["privateLibraries"] = config.PrivateLibrariesEnabled,
                ["posterBadges"] = config.PosterBadgesEnabled,
                ["linkBadges"] = config.LinkBadgesEnabled,
                ["detectedSegmentTag"] = config.DetectedSegmentTagEnabled,
                ["activityFeed"] = config.ActivityFeedEnabled,
                ["externalRatings"] = config.ExternalRatingsEnabled,
                ["elsewhere"] = config.ElsewhereEnabled,
                ["tmdbReviews"] = config.TmdbReviewsEnabled,
                ["seerr"] = config.SeerrEnabled,
                ["arr"] = config.ArrEnabled,
                ["archiveOnDelete"] = config.ArchiveOnDeleteEnabled,
                ["signInForMedia"] = config.RequireSignInForMedia
            }
        };
    }

    /// <summary>
    /// Gets the signed in user's bookmarks in an item.
    /// </summary>
    /// <param name="itemId">The item.</param>
    /// <response code="200">The bookmarks, earliest first.</response>
    /// <returns>The bookmarks of the item.</returns>
    [HttpGet("Items/{itemId}/Bookmarks")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<BookmarkDto>> GetBookmarks([FromRoute] Guid itemId)
    {
        var user = _userManager.GetUserById(User.GetUserId());
        return user is null
            ? NotFound()
            : Ok(CustomizationHelper.GetBookmarks(user.GetPreference(PreferenceKind.Bookmarks), itemId));
    }

    /// <summary>
    /// Gets all of the signed in user's bookmarks, with the items they belong to. Items the user can no longer see are left out.
    /// </summary>
    /// <response code="200">The bookmarks, grouped by item.</response>
    /// <response code="404">User not found.</response>
    /// <returns>All bookmarks.</returns>
    [HttpGet("Bookmarks")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<IReadOnlyList<BookmarkDto>> GetAllBookmarks()
    {
        var user = _userManager.GetUserById(User.GetUserId());
        if (user is null)
        {
            return NotFound();
        }

        var result = new List<BookmarkDto>();
        foreach (var group in CustomizationHelper.ParseAll(user.GetPreference(PreferenceKind.Bookmarks)).GroupBy(b => b.ItemId))
        {
            var item = _libraryManager.GetItemById<MediaBrowser.Controller.Entities.BaseItem>(group.Key, user.Id);
            if (item is null)
            {
                continue;
            }

            foreach (var bookmark in group.OrderBy(b => b.Seconds))
            {
                result.Add(new BookmarkDto
                {
                    Seconds = bookmark.Seconds,
                    Label = bookmark.Label,
                    ItemId = item.Id,
                    ItemName = item.Name,
                    SeriesName = (item as MediaBrowser.Controller.Entities.TV.Episode)?.SeriesName,
                    ItemType = item.GetBaseItemKind().ToString()
                });
            }
        }

        return result;
    }

    /// <summary>
    /// Bookmarks a position in an item.
    /// </summary>
    /// <param name="itemId">The item.</param>
    /// <param name="request">The position.</param>
    /// <response code="204">Saved.</response>
    /// <response code="400">The position is out of range or the limit is reached.</response>
    /// <response code="404">User or item not found.</response>
    /// <returns>A <see cref="NoContentResult"/>.</returns>
    [HttpPost("Items/{itemId}/Bookmarks")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> AddBookmark([FromRoute] Guid itemId, [FromBody] BookmarkRequestDto request)
    {
        var user = _userManager.GetUserById(User.GetUserId());
        var item = _libraryManager.GetItemById<MediaBrowser.Controller.Entities.BaseItem>(itemId, User.GetUserId());
        if (user is null || item is null)
        {
            return NotFound();
        }

        var saved = await _userManager.ChangeUserAsync(
            user.Id,
            u =>
            {
                var updated = CustomizationHelper.Add(u.GetPreference(PreferenceKind.Bookmarks), itemId, request.Seconds, request.Label);
                if (updated is null)
                {
                    return false;
                }

                u.SetPreference(PreferenceKind.Bookmarks, updated);
                return true;
            }).ConfigureAwait(false);
        return saved ? NoContent() : BadRequest("The bookmark is out of range, or there are too many.");
    }

    /// <summary>
    /// Removes a bookmark.
    /// </summary>
    /// <param name="itemId">The item.</param>
    /// <param name="seconds">The position of the bookmark.</param>
    /// <response code="204">Removed, or it was not there.</response>
    /// <response code="404">User not found.</response>
    /// <returns>A <see cref="NoContentResult"/>.</returns>
    [HttpDelete("Items/{itemId}/Bookmarks")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> RemoveBookmark([FromRoute] Guid itemId, [FromQuery] int seconds)
    {
        var saved = await _userManager.ChangeUserAsync(
            User.GetUserId(),
            user =>
            {
                user.SetPreference(PreferenceKind.Bookmarks, CustomizationHelper.Remove(user.GetPreference(PreferenceKind.Bookmarks), itemId, seconds));
                return true;
            }).ConfigureAwait(false);
        return saved ? NoContent() : NotFound();
    }
}
