using MediaBrowser.Controller.Configuration;

namespace Jellyfin.Server.Migrations.Routines;

/// <summary>
/// Makes the limits of the detection automatic for servers that still have the numbers that were the same for every machine.
/// Runs once, so choosing one of those numbers afterwards sticks.
/// </summary>
#pragma warning disable CS0618 // Type or member is obsolete
[JellyfinMigration("2026-12-27T18:00:00", nameof(AutomaticLimits), "B0C7B7C3-1F5E-4B8E-9B43-6D1C2E0A5F97")]
public class AutomaticLimits : IMigrationRoutine
#pragma warning restore CS0618 // Type or member is obsolete
{
    private readonly IServerConfigurationManager _serverConfigurationManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="AutomaticLimits"/> class.
    /// </summary>
    /// <param name="serverConfigurationManager">Instance of the <see cref="IServerConfigurationManager"/> interface.</param>
    public AutomaticLimits(IServerConfigurationManager serverConfigurationManager)
    {
        _serverConfigurationManager = serverConfigurationManager;
    }

    /// <inheritdoc/>
    public void Perform()
    {
        var options = _serverConfigurationManager.Configuration.IntroDetectionOptions;
        options.FilesAtOnce = options.FilesAtOnce == 1 ? 0 : options.FilesAtOnce;
        options.SeasonsAtOnce = options.SeasonsAtOnce == 2 ? 0 : options.SeasonsAtOnce;
        _serverConfigurationManager.SaveConfiguration();
    }
}
