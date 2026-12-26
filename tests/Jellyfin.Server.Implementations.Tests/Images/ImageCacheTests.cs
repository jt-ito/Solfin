using System;
using System.IO;
using Jellyfin.Drawing;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Images;

public sealed class ImageCacheTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory().FullName;

    private string CacheFile => Path.Combine(_directory, "a.webp");

    public void Dispose() => Directory.Delete(_directory, true);

    [Fact]
    public void EncodeToCache_ImageIsOnlyThereWhenComplete()
    {
        var isUsable = ImageProcessor.EncodeToCache(CacheFile, path =>
        {
            File.WriteAllText(path, "half");
            Assert.False(File.Exists(CacheFile));
            File.AppendAllText(path, "+half");
            return path;
        });

        Assert.True(isUsable);
        Assert.Equal("half+half", File.ReadAllText(CacheFile));
        Assert.Single(Directory.GetFiles(_directory));
    }

    [Fact]
    public void EncodeToCache_Fails_LeavesNothing()
    {
        Assert.Throws<InvalidDataException>(() => ImageProcessor.EncodeToCache(CacheFile, path =>
        {
            File.WriteAllText(path, "half");
            throw new InvalidDataException();
        }));

        Assert.Empty(Directory.GetFiles(_directory));
    }

    [Theory]
    [InlineData(29, 0)]
    [InlineData(2, 2)]
    public void KeepInCache_ImageInUse_IsNotOldForTheCleanUp(int daysOld, int expectedDaysOld)
    {
        File.WriteAllText(CacheFile, "image");
        File.SetLastWriteTimeUtc(CacheFile, DateTime.UtcNow.AddDays(-daysOld));

        ImageProcessor.KeepInCache(CacheFile);

        Assert.Equal(expectedDaysOld, (DateTime.UtcNow - File.GetLastWriteTimeUtc(CacheFile)).TotalDays, 0.1);
    }

    [Fact]
    public void KeepInCache_ImageIsGone_DoesNotFail()
        => ImageProcessor.KeepInCache(Path.Combine(_directory, "gone.webp"));

    [Fact]
    public void EncodeToCache_OriginalIsUsed_ReturnsFalse()
        => Assert.False(ImageProcessor.EncodeToCache(Path.Combine(_directory, "new", "a.webp"), _ => "original.jpg"));

    [Fact]
    public void EncodeToCache_FolderIsMadeByTheEncoder_Works()
        => Assert.True(ImageProcessor.EncodeToCache(Path.Combine(_directory, "new", "a.webp"), path =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "image");
            return path;
        }));
}
