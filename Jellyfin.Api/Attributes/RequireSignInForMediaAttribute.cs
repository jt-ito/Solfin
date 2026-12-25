using System;
using MediaBrowser.Controller.Configuration;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Api.Attributes;

/// <summary>
/// For the endpoints that hand out media to whoever knows an item id: turns anonymous callers away when the
/// administrator has asked for sign-in. Off by default, because older players fetch media without their token.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class RequireSignInForMediaAttribute : Attribute, IAuthorizationFilter
{
    /// <inheritdoc />
    public void OnAuthorization(AuthorizationFilterContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var config = context.HttpContext.RequestServices.GetRequiredService<IServerConfigurationManager>();
        if (config.Configuration.RequireSignInForMedia && context.HttpContext.User.Identity?.IsAuthenticated != true)
        {
            context.Result = new UnauthorizedResult();
        }
    }
}
