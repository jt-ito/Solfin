using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;

namespace Emby.Server.Implementations.Library.Validators;

/// <summary>
/// Keeps the "archived" tag true to what is on disk: a file that was put back loses it.
/// </summary>
public class ArchivePostScanTask : ILibraryPostScanTask
{
    private readonly ILibraryManager _libraryManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="ArchivePostScanTask"/> class.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    public ArchivePostScanTask(ILibraryManager libraryManager)
    {
        _libraryManager = libraryManager;
    }

    /// <inheritdoc />
    public async Task Run(IProgress<double> progress, CancellationToken cancellationToken)
    {
        // Only what already carries the tag is looked at, so a library without archives costs one query.
        var tagged = _libraryManager.GetItemList(new InternalItemsQuery
        {
            Tags = [ArchiveStub.Tag],
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Episode, BaseItemKind.Season, BaseItemKind.Series],
            Recursive = true
        });

        foreach (var item in tagged)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var archived = item is Folder folder
                ? folder.GetRecursiveChildren(i => i is Video && !i.IsVirtualItem).All(v => ArchiveStub.IsStub(v.Path))
                : ArchiveStub.IsStub(item.Path);
            await ArchiveStub.SetTag(item, archived).ConfigureAwait(false);
        }

        progress.Report(100);
    }
}
