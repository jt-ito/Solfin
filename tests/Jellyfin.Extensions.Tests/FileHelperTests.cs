using System.IO;
using Xunit;

namespace Jellyfin.Extensions.Tests;

public static class FileHelperTests
{
    [Fact]
    public static void CreateEmpty_Valid_Correct()
    {
        var path = Path.Join(Path.GetTempPath(), Path.GetRandomFileName());
        var fileInfo = new FileInfo(path);

        Assert.False(fileInfo.Exists);

        FileHelper.CreateEmpty(path);

        fileInfo.Refresh();
        Assert.True(fileInfo.Exists);

        File.Delete(path);
    }

    [Fact]
    public static void WriteAllBytesSafely_ReplacesContentsAndLeavesNothingBehind()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Join(directory.FullName, "config.xml");
            FileHelper.WriteAllBytesSafely(path, "a long first version"u8);
            FileHelper.WriteAllBytesSafely(path, "short"u8);

            Assert.Equal("short", File.ReadAllText(path));
            Assert.Equal([path], Directory.GetFiles(directory.FullName));
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
