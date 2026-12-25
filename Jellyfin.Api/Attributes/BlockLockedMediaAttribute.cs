using System;
using System.Linq;
using Jellyfin.Api.Extensions;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Api.Attributes;

/// <summary>
/// For the endpoints that hand out media by item id: titles in a private library that is locked are not found.
/// A title that was opened while it was visible plays on, so nothing stops halfway when the unlock runs out.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class BlockLockedMediaAttribute : ActionFilterAttribute
{
    /// <inheritdoc />
    public override void OnActionExecuting(ActionExecutingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        foreach (var (name, value) in context.ActionArguments)
        {
            // Some endpoints take the id in the query as well, and one takes that of another version
            if (value is Guid id
                && name is "itemId" or "routeItemId" or "videoId" or "mediaSourceId"
                && !MayPlay(context, id))
            {
                context.Result = new NotFoundResult();
                return;
            }
        }
    }

    private static bool MayPlay(ActionExecutingContext context, Guid itemId)
    {
        var caller = context.HttpContext.User;
        var isSignedIn = caller.Identity?.IsAuthenticated == true;
        if (isSignedIn && caller.GetIsApiKey())
        {
            return true;
        }

        var userId = isSignedIn ? caller.GetUserId() : Guid.Empty;
        if (PrivateLibraryAccess.KeepPlaying(userId, itemId))
        {
            return true;
        }

        var services = context.HttpContext.RequestServices;
        var item = services.GetRequiredService<ILibraryManager>().GetItemById(itemId);
        if (item is null)
        {
            return true;
        }

        var userManager = services.GetRequiredService<IUserManager>();
        if (userId.Equals(default))
        {
            // Older players do not say who they are. They ask for the playback info first, which does, so whoever may
            // see the title was let through above.
            return !userManager.GetUsers().Any(u => PrivateLibraryAccess.IsInLockedLibrary(u, item));
        }

        var user = userManager.GetUserById(userId);
        if (user is null)
        {
            return true;
        }

        if (PrivateLibraryAccess.IsInLockedLibrary(user, item))
        {
            return false;
        }

        if (item.IsVisible(user))
        {
            PrivateLibraryAccess.StartPlaying(userId, itemId);
        }

        return true;
    }
}
