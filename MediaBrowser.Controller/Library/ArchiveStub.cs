using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Model.Entities;

namespace MediaBrowser.Controller.Library;

/// <summary>
/// Archiving: the media file is swapped for a tiny placeholder, so the disk space is freed while the title,
/// its metadata and watch history stay. The file on disk says whether a title is archived; the tag only shows it.
/// </summary>
public static class ArchiveStub
{
    /// <summary>The tag an archived title carries.</summary>
    public const string Tag = "Solfin Archived";

    private const string Marker = "SOLFIN-ARCHIVE";

    /// <summary>
    /// Whether the file is an archive placeholder.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>True for a placeholder.</returns>
    public static bool IsStub(string? path)
    {
        var file = string.IsNullOrEmpty(path) ? null : new FileInfo(path);
        return file is { Exists: true, Length: > 0 and < 256 }
            && File.ReadAllText(file.FullName).StartsWith(Marker, StringComparison.Ordinal);
    }

    /// <summary>
    /// Replaces a file with a placeholder. The placeholder is written beside it first, so a failure leaves the file alone.
    /// </summary>
    /// <param name="path">The file.</param>
    public static void Write(string path)
    {
        var temporary = path + ".solfin-tmp";
        File.WriteAllText(temporary, Marker + "\nThe media was archived to free disk space. Put the file back under this name to restore it.\n", Encoding.UTF8);
        File.Move(temporary, path, true);
    }

    /// <summary>
    /// Archives a movie, an episode, a season or a series instead of deleting it.
    /// </summary>
    /// <param name="item">The item somebody asked to delete.</param>
    /// <returns>False when there is nothing left to archive, so that the delete goes ahead as usual.</returns>
    public static async Task<bool> TryArchive(BaseItem item)
    {
        var videos = VideosOf(item);
        var archivable = videos.Where(CanArchive).ToList();
        foreach (var video in archivable)
        {
            foreach (var path in FilesOf(video).Where(p => File.Exists(p) && !IsStub(p)))
            {
                Write(path);
            }

            await SetTag(video, true).ConfigureAwait(false);
        }

        if (archivable.Count > 0 && item is Folder folder)
        {
            // A series carries its seasons along.
            var containers = folder.GetRecursiveChildren(i => i is Season).Append(folder);
            foreach (var container in containers.OfType<Folder>())
            {
                if (VideosOf(container).All(v => IsStub(v.Path)))
                {
                    await SetTag(container, true).ConfigureAwait(false);
                }
            }
        }

        return archivable.Count > 0;
    }

    /// <summary>
    /// Puts the tag on an item or takes it off.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="archived">Whether it is archived.</param>
    /// <returns>A task.</returns>
    public static async Task SetTag(BaseItem item, bool archived)
    {
        if (item.Tags.Contains(Tag) == archived)
        {
            return;
        }

        item.Tags = archived ? [.. item.Tags, Tag] : item.Tags.Where(t => t != Tag).ToArray();
        await item.UpdateToRepositoryAsync(ItemUpdateType.MetadataEdit, CancellationToken.None).ConfigureAwait(false);
    }

    private static IReadOnlyList<Video> VideosOf(BaseItem item) => item switch
    {
        Movie or Episode => [(Video)item],
        Series or Season => ((Folder)item).GetRecursiveChildren(i => i is Episode).OfType<Video>().ToList(),
        _ => []
    };

    private static IEnumerable<string> FilesOf(Video video)
        => new[] { video.Path }.Concat(video.AdditionalParts).Concat(video.LocalAlternateVersions);

    // Disc folders, shortcuts and disc images are left to the normal delete.
    private static bool CanArchive(Video video)
        => video.IsFileProtocol
            && video.VideoType == VideoType.VideoFile
            && !video.IsShortcut
            && !video.Path.EndsWith(".iso", StringComparison.OrdinalIgnoreCase)
            && File.Exists(video.Path)
            && !IsStub(video.Path);
}
