namespace MediaBrowser.Model.Configuration;

/// <summary>
/// Sharing the server's upload between those who watch from outside the local network. Off until an administrator
/// switches it on and enters the upload speed. All speeds are in Mbps.
/// </summary>
public class AdaptiveBitrateOptions
{
    /// <summary>
    /// Gets or sets a value indicating whether remote video playback is limited.
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Gets or sets the upload speed of the server's connection; nothing is limited while it is 0.
    /// </summary>
    public double UploadMbps { get; set; }

    /// <summary>
    /// Gets or sets the share of the upload that is never given to streams.
    /// </summary>
    public int ReservePercent { get; set; } = 15;

    /// <summary>Gets or sets the most a TV gets.</summary>
    public double TvMaxMbps { get; set; } = 15;

    /// <summary>Gets or sets what a TV gets even when the upload is full.</summary>
    public double TvMinMbps { get; set; } = 4;

    /// <summary>Gets or sets the most a tablet gets.</summary>
    public double TabletMaxMbps { get; set; } = 8;

    /// <summary>Gets or sets what a tablet gets even when the upload is full.</summary>
    public double TabletMinMbps { get; set; } = 3;

    /// <summary>Gets or sets the most a phone gets.</summary>
    public double PhoneMaxMbps { get; set; } = 5;

    /// <summary>Gets or sets what a phone gets even when the upload is full.</summary>
    public double PhoneMinMbps { get; set; } = 1.5;

    /// <summary>Gets or sets the most a web browser, or a device that is not recognised, gets.</summary>
    public double WebMaxMbps { get; set; } = 8;

    /// <summary>Gets or sets what a web browser gets even when the upload is full.</summary>
    public double WebMinMbps { get; set; } = 2;
}
