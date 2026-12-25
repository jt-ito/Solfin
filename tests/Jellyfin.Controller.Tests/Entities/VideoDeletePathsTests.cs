using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Model.IO;
using Moq;
using Xunit;

namespace Jellyfin.Controller.Tests.Entities;

[Collection("LibraryManagerTests")]
public class VideoDeletePathsTests
{
    private static List<string> Delete(params (string Name, bool IsDirectory)[] entries)
    {
        var folder = Path.Combine(Path.GetTempPath(), "home");
        var fileSystem = new Mock<IFileSystem>();
        fileSystem.Setup(f => f.GetFileSystemEntries(folder, false)).Returns(entries.Select(e => new FileSystemMetadata
        {
            Name = e.Name,
            FullName = Path.Combine(folder, e.Name),
            IsDirectory = e.IsDirectory
        }));
        BaseItem.FileSystem = fileSystem.Object;

        var video = new Video { Path = Path.Combine(folder, "clip.mp4") };
        return video.GetDeletePaths().Select(p => Path.GetFileName(p.FullName)).ToList();
    }

    [Fact]
    public void GetDeletePaths_OnlyItsOwnFiles_DeletesTheFolder()
        => Assert.Equal(["home"], Delete(("clip.mp4", false), ("clip.en.srt", false), ("poster.jpg", false), ("fanart-2.jpg", false), ("extras", true), ("clip.trickplay", true)));

    [Theory]
    [InlineData("Videos", true)]
    [InlineData("holiday.jpg", false)]
    [InlineData("other.mkv", false)]
    [InlineData("notes.txt", false)]
    public void GetDeletePaths_SomethingElseInTheFolder_LeavesIt(string other, bool isDirectory)
        => Assert.Equal(["clip.mp4", "clip.en.srt"], Delete(("clip.en.srt", false), ("clip.mp4", false), (other, isDirectory)));
}
