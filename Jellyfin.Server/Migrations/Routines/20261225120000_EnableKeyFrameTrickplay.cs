using MediaBrowser.Controller.Configuration;

namespace Jellyfin.Server.Migrations.Routines;

/// <summary>
/// Turns on key frame only extraction for servers that were set up when it was off by default. Runs once, so turning it
/// off again afterwards sticks.
/// </summary>
#pragma warning disable CS0618 // Type or member is obsolete
[JellyfinMigration("2026-12-25T12:00:00", nameof(EnableKeyFrameTrickplay), "3E6E3E5B-52B8-4A0C-9C0B-6F6B1B1D7F0A")]
public class EnableKeyFrameTrickplay : IMigrationRoutine
#pragma warning restore CS0618 // Type or member is obsolete
{
    private readonly IServerConfigurationManager _serverConfigurationManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="EnableKeyFrameTrickplay"/> class.
    /// </summary>
    /// <param name="serverConfigurationManager">Instance of the <see cref="IServerConfigurationManager"/> interface.</param>
    public EnableKeyFrameTrickplay(IServerConfigurationManager serverConfigurationManager)
    {
        _serverConfigurationManager = serverConfigurationManager;
    }

    /// <inheritdoc/>
    public void Perform()
    {
        _serverConfigurationManager.Configuration.TrickplayOptions.EnableKeyFrameOnlyExtraction = true;
        _serverConfigurationManager.SaveConfiguration();
    }
}
