namespace Emby.Server.Implementations.Library.Segments;

/// <summary>
/// Keeps the fingerprints of episodes, so that an episode added to a season later does not mean reading all the others again.
/// </summary>
internal interface IFingerprintStore
{
    /// <summary>
    /// Gets the fingerprint kept of the start or the end of an episode.
    /// </summary>
    /// <param name="episode">The episode.</param>
    /// <param name="atStart">True for the start, false for the end.</param>
    /// <returns>The fingerprint; null when none is kept of this version of the file.</returns>
    AudioFingerprint? Load(EpisodeFile episode, bool atStart);

    /// <summary>
    /// Keeps the fingerprint of the start or the end of an episode.
    /// </summary>
    /// <param name="episode">The episode.</param>
    /// <param name="atStart">True for the start, false for the end.</param>
    /// <param name="fingerprint">The fingerprint.</param>
    void Save(EpisodeFile episode, bool atStart, AudioFingerprint fingerprint);
}
