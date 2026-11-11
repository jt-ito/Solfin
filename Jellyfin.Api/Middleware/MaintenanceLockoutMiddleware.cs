using System;
using System.Threading.Tasks;
using Jellyfin.Api.Constants;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Model.Configuration;
using Microsoft.AspNetCore.Http;

namespace Jellyfin.Api.Middleware;

/// <summary>
/// While maintenance locks users out, answers requests from signed in people who are not administrators with 503,
/// so their playback stops and nothing they do reaches the server.
/// </summary>
public class MaintenanceLockoutMiddleware
{
    // What a locked out client still needs: the status itself, who the server is, and a way to sign out.
    private static readonly string[] _allowedPaths = ["/System/Maintenance", "/System/Info/Public", "/Sessions/Logout"];

    private readonly RequestDelegate _next;

    /// <summary>
    /// Initializes a new instance of the <see cref="MaintenanceLockoutMiddleware"/> class.
    /// </summary>
    /// <param name="next">The next delegate in the pipeline.</param>
    public MaintenanceLockoutMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    /// <summary>
    /// Executes the middleware action.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="configurationManager">The server configuration.</param>
    /// <returns>The async task.</returns>
    public async Task Invoke(HttpContext httpContext, IServerConfigurationManager configurationManager)
    {
        var isUser = httpContext.User.Identity?.IsAuthenticated == true && !httpContext.User.IsInRole(UserRoles.Administrator);
        if (isUser && !IsAllowed(httpContext.Request.Path))
        {
            var status = MaintenanceMode.GetStatus(configurationManager.Configuration, DateTime.UtcNow);
            if (status.Active && status.LocksOutUsers)
            {
                httpContext.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                if (status.EndsAt is not null)
                {
                    var wait = (int)Math.Max(1, (status.EndsAt.Value - DateTime.UtcNow).TotalSeconds);
                    httpContext.Response.Headers.RetryAfter = wait.ToString(System.Globalization.CultureInfo.InvariantCulture);
                }

                return;
            }
        }

        await _next(httpContext).ConfigureAwait(false);
    }

    private static bool IsAllowed(PathString path)
    {
        foreach (var allowed in _allowedPaths)
        {
            if (path.StartsWithSegments(allowed, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
