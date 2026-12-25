using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jellyfin.Api.Extensions;
using Jellyfin.Api.Helpers;
using Jellyfin.Api.Models.PrivateLibraryDtos;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Api.Controllers;

/// <summary>
/// Lets a user hide libraries behind the PIN of their hidden content. A private library is gone everywhere for that
/// user until the PIN is entered, and hides again after a while or when locked.
/// </summary>
[Route("UserLibraries/Private")]
[Authorize]
public class PrivateLibrariesController : BaseJellyfinApiController
{
    private const string PinHeader = "X-Hidden-Content-Pin";

    private readonly IUserManager _userManager;
    private readonly ILibraryManager _libraryManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="PrivateLibrariesController"/> class.
    /// </summary>
    /// <param name="userManager">Instance of the <see cref="IUserManager"/> interface.</param>
    /// <param name="libraryManager">Instance of the <see cref="ILibraryManager"/> interface.</param>
    public PrivateLibrariesController(IUserManager userManager, ILibraryManager libraryManager)
    {
        _userManager = userManager;
        _libraryManager = libraryManager;
    }

    /// <summary>
    /// Gets whether the signed in user has private libraries and whether they are showing.
    /// </summary>
    /// <response code="200">The status.</response>
    /// <response code="404">User not found.</response>
    /// <returns>Whether private libraries exist and are showing.</returns>
    [HttpGet("Status")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<PrivateLibraryStatusDto> GetStatus()
    {
        var user = GetUser();
        return user is null ? NotFound() : ToStatus(user);
    }

    /// <summary>
    /// Shows the private libraries for a while, if the PIN is right.
    /// </summary>
    /// <param name="unlock">The PIN.</param>
    /// <response code="200">Unlocked.</response>
    /// <response code="403">The PIN is wrong.</response>
    /// <response code="404">User not found.</response>
    /// <response code="429">Too many wrong PINs.</response>
    /// <returns>Whether private libraries exist and are showing.</returns>
    [HttpPost("Unlock")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public ActionResult<PrivateLibraryStatusDto> Unlock([FromBody] PrivateLibraryUnlockDto unlock)
    {
        var user = GetUser();
        if (user is null)
        {
            return NotFound();
        }

        var refused = CheckPin(user, unlock.Pin);
        if (refused is not null)
        {
            return refused;
        }

        PrivateLibraryAccess.Unlock(user.Id);
        return ToStatus(user);
    }

    /// <summary>
    /// Hides the private libraries again.
    /// </summary>
    /// <response code="204">Locked.</response>
    /// <returns>A <see cref="NoContentResult"/>.</returns>
    [HttpPost("Lock")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public ActionResult Lock()
    {
        PrivateLibraryAccess.Lock(User.GetUserId());
        return NoContent();
    }

    /// <summary>
    /// Lists the private libraries. Needs the PIN in the X-Hidden-Content-Pin header.
    /// </summary>
    /// <response code="200">The libraries.</response>
    /// <response code="403">The PIN is missing or wrong.</response>
    /// <response code="404">User not found.</response>
    /// <response code="429">Too many wrong PINs.</response>
    /// <returns>The user's private libraries.</returns>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public ActionResult<IReadOnlyList<PrivateLibraryDto>> GetPrivateLibraries()
    {
        var user = GetUser();
        if (user is null)
        {
            return NotFound();
        }

        var refused = CheckPin(user, null, noPinIsFine: true);
        if (refused is not null)
        {
            return refused;
        }

        var result = new List<PrivateLibraryDto>();
        foreach (var id in PrivateLibraryAccess.GetPrivateLibraryIds(user))
        {
            // Looked up directly: while locked the library is not visible to the user, but this is the user's own list.
            if (_libraryManager.GetItemById(id) is { } library)
            {
                result.Add(new PrivateLibraryDto { Id = library.Id, Name = library.Name });
            }
        }

        return result;
    }

    /// <summary>
    /// Makes a library private. The user needs a PIN first. The library hides right away.
    /// </summary>
    /// <param name="libraryId">The library.</param>
    /// <response code="204">The library is private.</response>
    /// <response code="400">There is no PIN yet, the item is not a library, or the list is full.</response>
    /// <response code="403">The PIN is missing or wrong.</response>
    /// <response code="404">User or library not found.</response>
    /// <response code="429">Too many wrong PINs.</response>
    /// <returns>A <see cref="NoContentResult"/>.</returns>
    [HttpPost("{libraryId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult> AddPrivateLibrary([FromRoute] Guid libraryId)
    {
        var user = GetUser();
        if (user is null)
        {
            return NotFound();
        }

        if (GetStoredPin(user) is null)
        {
            return BadRequest("Set a PIN for hidden content first.");
        }

        var refused = CheckPin(user, null, noPinIsFine: true);
        if (refused is not null)
        {
            return refused;
        }

        var library = _libraryManager.GetItemById(libraryId);
        if (library is null || !library.IsVisible(user))
        {
            return NotFound();
        }

        if (library is not CollectionFolder)
        {
            return BadRequest("Only libraries can be made private.");
        }

        // The PIN is looked at again, as it could have been removed just now.
        var saved = await Change(user, u => GetStoredPin(u) is null ? null : PrivateLibrariesHelper.Add(PrivateLibraryAccess.GetPrivateLibraryIds(u), libraryId)).ConfigureAwait(false);
        if (!saved)
        {
            return BadRequest("Too many private libraries.");
        }

        // Hide it right away, even if the libraries were showing.
        PrivateLibraryAccess.Lock(user.Id);
        return NoContent();
    }

    /// <summary>
    /// Makes a library public again. Needs the PIN in the X-Hidden-Content-Pin header.
    /// </summary>
    /// <param name="libraryId">The library.</param>
    /// <response code="204">The library is no longer private.</response>
    /// <response code="403">The PIN is missing or wrong.</response>
    /// <response code="404">User not found.</response>
    /// <response code="429">Too many wrong PINs.</response>
    /// <returns>A <see cref="NoContentResult"/>.</returns>
    [HttpDelete("{libraryId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult> RemovePrivateLibrary([FromRoute] Guid libraryId)
    {
        var user = GetUser();
        if (user is null)
        {
            return NotFound();
        }

        var refused = CheckPin(user, null, noPinIsFine: true);
        if (refused is not null)
        {
            return refused;
        }

        await Change(user, u => PrivateLibrariesHelper.Remove(PrivateLibraryAccess.GetPrivateLibraryIds(u), libraryId)).ConfigureAwait(false);
        return NoContent();
    }

    private static PrivateLibraryStatusDto ToStatus(User user)
    {
        var unlocked = PrivateLibraryAccess.IsUnlocked(user.Id, out var until);
        return new PrivateLibraryStatusDto
        {
            Active = PrivateLibraryAccess.GetPrivateLibraryIds(user).Length > 0,
            Unlocked = unlocked,
            UnlockedUntil = unlocked ? until : null
        };
    }

    private static string? GetStoredPin(User user)
        => user.GetPreference(PreferenceKind.HiddenContentPin).FirstOrDefault(p => !string.IsNullOrEmpty(p));

    private User? GetUser() => _userManager.GetUserById(User.GetUserId());

    private Task<bool> Change(User user, Func<User, Guid[]?> change)
        => _userManager.ChangeUserAsync(
            user.Id,
            u =>
            {
                var updated = change(u);
                if (updated is null)
                {
                    return false;
                }

                u.SetPreference(PreferenceKind.PrivateLibraries, updated.Select(id => id.ToString("N")).ToArray());
                return true;
            });

    /// <summary>
    /// Checks the PIN. Returns the response to send when it is not accepted, or null to go on.
    /// </summary>
    private ActionResult? CheckPin(User user, string? pin, bool noPinIsFine = false)
    {
        var stored = GetStoredPin(user);
        if (stored is null)
        {
            // Without a PIN there is nothing to unlock, and nothing can be private, so listing or removing has nothing to protect.
            return noPinIsFine ? null : StatusCode(StatusCodes.Status403Forbidden);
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
