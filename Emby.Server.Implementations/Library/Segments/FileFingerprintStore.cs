using System;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Emby.Server.Implementations.Library.Segments;

/// <summary>
/// Keeps fingerprints in files, one for every start and end of an episode.
/// </summary>
internal sealed class FileFingerprintStore : IFingerprintStore
{
    private readonly string _folder;
    private readonly string _start;

    /// <summary>
    /// Initializes a new instance of the <see cref="FileFingerprintStore"/> class.
    /// </summary>
    /// <param name="folder">Where the files are kept.</param>
    /// <param name="searchMinutes">How many minutes at the start of an episode are read.</param>
    /// <param name="searchPercent">How much of an episode is read there at most.</param>
    public FileFingerprintStore(string folder, int searchMinutes = 13, int searchPercent = 55)
    {
        _folder = folder;
        _start = (searchMinutes, searchPercent) == (13, 55) ? "s2" : FormattableString.Invariant($"s2m{searchMinutes}p{searchPercent}");
    }

    /// <inheritdoc />
    public AudioFingerprint? Load(EpisodeFile episode, bool atStart)
    {
        ArgumentNullException.ThrowIfNull(episode);

        try
        {
            var file = FileOf(episode, atStart);
            if (!File.Exists(file))
            {
                return null;
            }

            var bytes = File.ReadAllBytes(file);
            var count = bytes.Length / 5;
            var hashes = new uint[count];
            var valid = new bool[count];
            Buffer.BlockCopy(bytes, 0, hashes, 0, count * 4);
            for (var i = 0; i < count; i++)
            {
                valid[i] = bytes[(count * 4) + i] != 0;
            }

            return new AudioFingerprint(hashes, valid);
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public void Save(EpisodeFile episode, bool atStart, AudioFingerprint fingerprint)
    {
        ArgumentNullException.ThrowIfNull(episode);
        ArgumentNullException.ThrowIfNull(fingerprint);

        try
        {
            Directory.CreateDirectory(_folder);
            var count = fingerprint.Hashes.Length;
            var bytes = new byte[count * 5];
            Buffer.BlockCopy(fingerprint.Hashes, 0, bytes, 0, count * 4);
            for (var i = 0; i < count; i++)
            {
                bytes[(count * 4) + i] = fingerprint.Valid[i] ? (byte)1 : (byte)0;
            }

            File.WriteAllBytes(FileOf(episode, atStart), bytes);
        }
        catch (IOException)
        {
            // It is only kept to save time
        }
    }

    private string FileOf(EpisodeFile episode, bool atStart)
    {
        // The duration is in the name as well: the window that was read depends on it ("s2": 13 minutes at the start)
        var name = FormattableString.Invariant($"{episode.Id:N}-{(atStart ? _start : "e")}-{(long)episode.DurationSeconds}-{new string(episode.Version.Where(char.IsLetterOrDigit).ToArray())}{(episode.AudioStream == 0 ? string.Empty : FormattableString.Invariant($"-a{episode.AudioStream}"))}.fp");
        return Path.Join(_folder, name);
    }
}
