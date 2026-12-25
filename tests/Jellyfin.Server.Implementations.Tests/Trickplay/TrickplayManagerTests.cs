using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations;
using Jellyfin.Server.Implementations.Tests.Item;
using Jellyfin.Server.Implementations.Trickplay;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Trickplay;

public sealed class TrickplayManagerTests : SqliteDbTestFixture
{
    [Fact]
    public async Task DeleteTrickplayDataAsync_DisposesDbContext()
    {
        var contexts = new List<JellyfinDbContext>();
        var factory = new Mock<IDbContextFactory<JellyfinDbContext>>();
        factory.Setup(f => f.CreateDbContextAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                var context = CreateDbContext();
                contexts.Add(context);
                return context;
            });

        // Only the database context factory is used when deleting trickplay data.
        var trickplayManager = new TrickplayManager(
            NullLogger<TrickplayManager>.Instance,
            null!,
            null!,
            null!,
            null!,
            null!,
            factory.Object,
            null!,
            null!,
            null!);

        await trickplayManager.DeleteTrickplayDataAsync(Guid.NewGuid(), CancellationToken.None);

        var context = Assert.Single(contexts);
        Assert.Throws<ObjectDisposedException>(() => context.Model);
    }

    [Fact]
    public void IsKnownFailure_OnlySameFileWithinRetention()
    {
        var marker = Path.GetTempFileName();
        try
        {
            File.WriteAllText(marker, "10 20");
            var now = DateTime.UtcNow;
            Assert.True(TrickplayManager.IsKnownFailure(marker, "10 20", now));
            Assert.False(TrickplayManager.IsKnownFailure(marker, "11 20", now));
            Assert.False(TrickplayManager.IsKnownFailure(marker, "10 20", now.AddDays(31)));
        }
        finally
        {
            File.Delete(marker);
        }

        Assert.False(TrickplayManager.IsKnownFailure(marker, "10 20", DateTime.UtcNow));
    }

    [Theory]
    [InlineData(".jellyfin-trickplay", false)]
    [InlineData("0.jpg", true)]
    [InlineData("notes.txt", true)]
    public void DeleteFolderWithoutTiles_KeepsWhatIsNotOurs(string fileName, bool isKept)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var output = root.CreateSubdirectory("Movie.trickplay").CreateSubdirectory("320 - 10x10");
            File.WriteAllText(Path.Combine(output.FullName, fileName), string.Empty);

            TrickplayManager.DeleteFolderWithoutTiles(output);

            Assert.Equal(isKept, File.Exists(Path.Combine(output.FullName, fileName)));
            Assert.Equal(isKept, Directory.Exists(Path.Combine(root.FullName, "Movie.trickplay")));
        }
        finally
        {
            root.Delete(true);
        }
    }
}
