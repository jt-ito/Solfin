using System;
using System.Linq;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Database.Implementations.Locking;
using Jellyfin.Database.Providers.Sqlite;
using Jellyfin.Server.Implementations.MediaSegments;
using MediaBrowser.Common.Extensions;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.MediaSegments;
using MediaBrowser.Model.Configuration;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.MediaSegments;

public class MediaSegmentManagerTests
{
    [Fact]
    public async Task GetSegmentsAsync_ShowsUninstalledProviders_HidesSwitchedOff()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        var options = new DbContextOptionsBuilder<JellyfinDbContext>().UseSqlite(connection).Options;
        JellyfinDbContext Context() => new(
            options,
            NullLogger<JellyfinDbContext>.Instance,
            new SqliteDatabaseProvider(null!, NullLogger<SqliteDatabaseProvider>.Instance),
            new NoLockBehavior(NullLogger<NoLockBehavior>.Instance));

        var item = new Movie { Id = Guid.NewGuid() };
        using (var db = Context())
        {
            await db.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
            Add(db, item.Id, "Intro Skipper", MediaSegmentType.Intro, 10);
            Add(db, item.Id, SegmentDetectionInfo.ProviderName, MediaSegmentType.Intro, 12);
            Add(db, item.Id, SegmentDetectionInfo.ProviderName, MediaSegmentType.Outro, 90);
            Add(db, item.Id, "Switched off", MediaSegmentType.Recap, 0);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var factory = new Mock<IDbContextFactory<JellyfinDbContext>>();
        factory.Setup(f => f.CreateDbContextAsync(default)).ReturnsAsync(Context);
        var detection = new Mock<IMediaSegmentProvider>();
        detection.Setup(p => p.Name).Returns(SegmentDetectionInfo.ProviderName);
        var manager = new MediaSegmentManager(NullLogger<MediaSegmentManager>.Instance, factory.Object, [detection.Object]);
        var library = new LibraryOptions
        {
            EnabledMediaSegmentProviders = [SegmentDetectionInfo.ProviderName],
            DisabledMediaSegmentProviders = ["Switched off"]
        };

        // The kept intro wins over the detected one, the detected outro is still there
        var shown = await manager.GetSegmentsAsync(item, null, library);
        Assert.Equal([10L, 90L], shown.Select(s => s.StartTicks));

        // Detection switched off: only the kept intro
        library.EnabledMediaSegmentProviders = [];
        shown = await manager.GetSegmentsAsync(item, null, library);
        Assert.Equal([10L], shown.Select(s => s.StartTicks));
    }

    private static void Add(JellyfinDbContext db, Guid itemId, string provider, MediaSegmentType type, long start)
        => db.MediaSegments.Add(new MediaSegment
        {
            Id = Guid.NewGuid(),
            ItemId = itemId,
            Type = type,
            StartTicks = start,
            EndTicks = start + 5,
            SegmentProviderId = provider.ToLowerInvariant().GetMD5().ToString("N")
        });
}
