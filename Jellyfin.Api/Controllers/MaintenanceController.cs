using System;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Model.Configuration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Api.Controllers;

/// <summary>
/// Tells clients whether the server is in maintenance, so the sign-in page can say so.
/// </summary>
[Route("System/Maintenance")]
public class MaintenanceController : BaseJellyfinApiController
{
    private readonly IServerConfigurationManager _configurationManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="MaintenanceController"/> class.
    /// </summary>
    /// <param name="configurationManager">Instance of the <see cref="IServerConfigurationManager"/> interface.</param>
    public MaintenanceController(IServerConfigurationManager configurationManager)
    {
        _configurationManager = configurationManager;
    }

    /// <summary>
    /// Gets the maintenance status. Open to everyone, since the sign-in page needs it.
    /// </summary>
    /// <response code="200">The maintenance status.</response>
    /// <returns>The status, with when it ends or starts and the message.</returns>
    [HttpGet]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<MaintenanceStatus> GetMaintenanceStatus()
        => MaintenanceMode.GetStatus(_configurationManager.Configuration, DateTime.UtcNow);
}
