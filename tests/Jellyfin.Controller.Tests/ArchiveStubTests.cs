using System.IO;
using MediaBrowser.Controller.Library;
using Xunit;

namespace Jellyfin.Controller.Tests;

public class ArchiveStubTests
{
    [Fact]
    public void Write_ReplacesFileWithSmallStub()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, new byte[4096]);
            Assert.False(ArchiveStub.IsStub(path));

            ArchiveStub.Write(path);

            Assert.True(ArchiveStub.IsStub(path));
            Assert.True(new FileInfo(path).Length < 256);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
