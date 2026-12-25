using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jellyfin.Api.Helpers;
using Jellyfin.Api.Models.HiddenContentDtos;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Api.Controllers;

/// <summary>
/// Lets a user hide items from lists, and protect the list of hidden items with a PIN.
/// Hiding only changes what lists show. Hidden items can still be opened and played.
/// </summary>
[Route("")]
[Authorize]
public class HiddenContentController : BaseJellyfinApiController
{
    private const string PinHeader = "X-Hidden-Content-Pin";

    private readonly IUserManager _userManager;
    private readonly ILibraryManager _libraryManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="HiddenContentController"/> class.
    /// </summary>
    /// <param name="userManager">Instance of the <see cref="IUserManager"/> interface.</param>
    /// <param name="libraryManager">Instance of the <see cref="ILibraryManager"/> interface.</param>
    public HiddenContentController(IUserManager userManager, ILibraryManager libraryManager)
    {
        _userManager = userManager;
        _libraryManager = libraryManager;
    }

    /// <summary>
    /// Gets how many items are hidden and whether a PIN protects the list.
    /// </summary>
    /// <param name="userId">The user whose hidden content is summarized. Defaults to the signed in user.</param>
    /// <response code="200">The summary.</response>
    /// <response code="404">User not found.</response>
    /// <returns>The count, the limit and whether a PIN is set.</returns>
    [HttpGet("UserItems/Hidden/Info")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<HiddenContentInfoDto> GetHiddenContentInfo([FromQuery] Guid? userId)
    {
        var user = GetUser(userId);
        if (user is null)
        {
            return NotFound();
        }

        return new HiddenContentInfoDto
        {
            Count = user.GetPreferenceValues<Guid>(PreferenceKind.HiddenContent).Length,
            Limit = HiddenContentHelper.MaxItems,
            HasPin = GetStoredPin(user) is not null
        };
    }

    /// <summary>
    /// Lists the hidden items. Needs the PIN in the X-Hidden-Content-Pin header if one is set.
    /// </summary>
    /// <param name="userId">The user whose hidden items are listed. Defaults to the signed in user.</param>
    /// <response code="200">The hidden items.</response>
    /// <response code="403">The PIN is missing or wrong.</response>
    /// <response code="404">User not found.</response>
    /// <response code="429">Too many wrong PINs.</response>
    /// <returns>The hidden items with their names and types.</returns>
    [HttpGet("UserItems/Hidden")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<IReadOnlyList<HiddenContentEntryDto>>> GetHiddenContent([FromQuery] Guid? userId)
    {
        var user = GetUser(userId);
        if (user is null)
        {
            return NotFound();
        }

        var refused = CheckPin(user);
        if (refused is not null)
        {
            return refused;
        }

        var ids = user.GetPreferenceValues<Guid>(PreferenceKind.HiddenContent);
        var entries = new List<HiddenContentEntryDto>();
        var gone = new List<Guid>();
        foreach (var id in ids)
        {
            // Looked up directly, so the hidden list itself does not hide them.
            var item = _libraryManager.GetItemById(id);
            if (item is null)
            {
                gone.Add(id);
                continue;
            }

            if (item.IsVisible(user))
            {
                entries.Add(ToEntry(item));
            }
        }

        // Items that were deleted from the library are dropped from the list, which also frees room.
        if (gone.Count > 0)
        {
            await ChangeIds(user, current => [.. current.Except(gone)]).ConfigureAwait(false);
        }

        return entries;
    }

    /// <summary>
    /// Hides an item from lists.
    /// </summary>
    /// <param name="itemId">The item id.</param>
    /// <param name="userId">The user who hides the item. Defaults to the signed in user.</param>
    /// <response code="204">The item is hidden.</response>
    /// <response code="400">The list is full.</response>
    /// <response code="404">User or item not found.</response>
    /// <returns>A <see cref="NoContentResult"/>.</returns>
    [HttpPost("UserItems/{itemId}/Hidden")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> HideItem([FromRoute] Guid itemId, [FromQuery] Guid? userId)
    {
        var user = GetUser(userId);
        var item = _libraryManager.GetItemById(itemId);
        if (user is null || item is null || !item.IsVisible(user))
        {
            return NotFound();
        }

        var saved = await ChangeIds(user, current => HiddenContentHelper.Add(current, itemId)).ConfigureAwait(false);
        return saved ? NoContent() : BadRequest("The hidden list is full.");
    }

    /// <summary>
    /// Shows an item in lists again. Needs the PIN in the X-Hidden-Content-Pin header if one is set.
    /// </summary>
    /// <param name="itemId">The item id.</param>
    /// <param name="userId">The user who shows the item again. Defaults to the signed in user.</param>
    /// <response code="204">The item is no longer hidden.</response>
    /// <response code="403">The PIN is missing or wrong.</response>
    /// <response code="404">User not found.</response>
    /// <response code="429">Too many wrong PINs.</response>
    /// <returns>A <see cref="NoContentResult"/>.</returns>
    [HttpDelete("UserItems/{itemId}/Hidden")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult> UnhideItem([FromRoute] Guid itemId, [FromQuery] Guid? userId)
    {
        var user = GetUser(userId);
        if (user is null)
        {
            return NotFound();
        }

        var refused = CheckPin(user);
        if (refused is not null)
        {
            return refused;
        }

        await ChangeIds(user, current => [.. current.Where(id => !id.Equals(itemId))]).ConfigureAwait(false);
        return NoContent();
    }

    /// <summary>
    /// Shows every hidden item in lists again. Needs the PIN in the X-Hidden-Content-Pin header if one is set.
    /// </summary>
    /// <param name="userId">The user whose hidden items are all shown again. Defaults to the signed in user.</param>
    /// <response code="204">Nothing is hidden any more.</response>
    /// <response code="403">The PIN is missing or wrong.</response>
    /// <response code="404">User not found.</response>
    /// <response code="429">Too many wrong PINs.</response>
    /// <returns>A <see cref="NoContentResult"/>.</returns>
    [HttpDelete("UserItems/Hidden")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult> UnhideAll([FromQuery] Guid? userId)
    {
        var user = GetUser(userId);
        if (user is null)
        {
            return NotFound();
        }

        var refused = CheckPin(user);
        if (refused is not null)
        {
            return refused;
        }

        await ChangeIds(user, _ => []).ConfigureAwait(false);
        return NoContent();
    }

    /// <summary>
    /// Sets or changes the PIN that protects the hidden list.
    /// </summary>
    /// <param name="pinDto">The new PIN, and the current one if there is one.</param>
    /// <param name="userId">The user whose PIN is set. Defaults to the signed in user.</param>
    /// <response code="204">The PIN is set.</response>
    /// <response code="400">The new PIN is not 4 to 8 digits.</response>
    /// <response code="403">The current PIN is missing or wrong.</response>
    /// <response code="404">User not found.</response>
    /// <response code="429">Too many wrong PINs.</response>
    /// <returns>A <see cref="NoContentResult"/>.</returns>
    [HttpPost("UserItems/Hidden/Pin")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult> SetPin([FromBody] HiddenContentPinDto pinDto, [FromQuery] Guid? userId)
    {
        var user = GetUser(userId);
        if (user is null)
        {
            return NotFound();
        }

        if (!HiddenContentHelper.IsValidPin(pinDto.NewPin))
        {
            return BadRequest("The PIN must be 4 to 8 digits.");
        }

        var refused = CheckPin(user, pinDto.CurrentPin);
        if (refused is not null)
        {
            return refused;
        }

        var hash = HiddenContentHelper.HashPin(pinDto.NewPin);
        await _userManager.ChangeUserAsync(
            user.Id,
            u =>
            {
                u.SetPreference(PreferenceKind.HiddenContentPin, [hash]);
                return true;
            }).ConfigureAwait(false);
        return NoContent();
    }

    /// <summary>
    /// Removes the PIN. Needs the current PIN in the X-Hidden-Content-Pin header.
    /// </summary>
    /// <param name="userId">The user whose PIN is removed. Defaults to the signed in user.</param>
    /// <response code="204">The PIN is removed.</response>
    /// <response code="400">There are private libraries that need the PIN.</response>
    /// <response code="403">The PIN is missing or wrong.</response>
    /// <response code="404">User not found.</response>
    /// <response code="429">Too many wrong PINs.</response>
    /// <returns>A <see cref="NoContentResult"/>.</returns>
    [HttpDelete("UserItems/Hidden/Pin")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult> RemovePin([FromQuery] Guid? userId)
    {
        var user = GetUser(userId);
        if (user is null)
        {
            return NotFound();
        }

        var refused = CheckPin(user);
        if (refused is not null)
        {
            return refused;
        }

        // Private libraries are only protected by this PIN, so it can not go while there are any.
        var saved = await _userManager.ChangeUserAsync(
            user.Id,
            u =>
            {
                if (PrivateLibraryAccess.GetPrivateLibraryIds(u).Length > 0)
                {
                    return false;
                }

                u.SetPreference(PreferenceKind.HiddenContentPin, []);
                return true;
            }).ConfigureAwait(false);
        return saved ? NoContent() : BadRequest("Make your private libraries public before removing the PIN.");
    }

    private static string? GetStoredPin(User user)
        => user.GetPreference(PreferenceKind.HiddenContentPin).FirstOrDefault(p => !string.IsNullOrEmpty(p));

    private static HiddenContentEntryDto ToEntry(BaseItem item)
    {
        var entry = new HiddenContentEntryDto
        {
            ItemId = item.Id,
            Name = item.Name,
            Type = item.GetBaseItemKind().ToString()
        };

        switch (item)
        {
            case Episode episode:
                entry.SeriesId = episode.SeriesId;
                entry.SeriesName = episode.SeriesName;
                entry.SeasonNumber = episode.ParentIndexNumber;
                entry.EpisodeNumber = episode.IndexNumber;
                break;
            case Season season:
                entry.SeriesId = season.SeriesId;
                entry.SeriesName = season.SeriesName;
                entry.SeasonNumber = season.IndexNumber;
                break;
        }

        return entry;
    }

    private User? GetUser(Guid? userId)
        => _userManager.GetUserById(RequestHelpers.GetUserId(User, userId));

    private Task<bool> ChangeIds(User user, Func<Guid[], Guid[]?> change)
        => _userManager.ChangeUserAsync(
            user.Id,
            u =>
            {
                var updated = change(u.GetPreferenceValues<Guid>(PreferenceKind.HiddenContent));
                if (updated is null)
                {
                    return false;
                }

                u.SetPreference(PreferenceKind.HiddenContent, updated.Select(id => id.ToString()).ToArray());
                return true;
            });

    /// <summary>
    /// Checks the PIN, if one is set. Returns the response to send when the PIN is not accepted, or null to go on.
    /// </summary>
    private ActionResult? CheckPin(User user, string? pin = null)
    {
        var stored = GetStoredPin(user);
        if (stored is null)
        {
            return null;
        }

        if (HiddenContentHelper.IsLockedOut(user.Id))
        {
            return StatusCode(StatusCodes.Status429TooManyRequests);
        }

        pin ??= Request.Headers[PinHeader].ToString();
        var accepted = HiddenContentHelper.VerifyPin(pin, stored);
        HiddenContentHelper.RecordAttempt(user.Id, accepted);
        return accepted ? null : StatusCode(StatusCodes.Status403Forbidden);
    }
}
