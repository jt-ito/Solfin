using System;
using System.Linq;
using Jellyfin.Api.Helpers;
using Xunit;

namespace Jellyfin.Api.Tests.Helpers;

public class PrivateLibrariesHelperTests
{
    private static readonly Guid _a = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid _b = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public void Add_AddsOnceAndKeepsOrder()
    {
        var list = PrivateLibrariesHelper.Add([], _a)!;
        list = PrivateLibrariesHelper.Add(list, _b)!;
        list = PrivateLibrariesHelper.Add(list, _a)!;
        Assert.Equal([_a, _b], list);
    }

    [Fact]
    public void Add_RefusesWhenFull()
    {
        var full = Enumerable.Range(0, PrivateLibrariesHelper.MaxLibraries).Select(_ => Guid.NewGuid()).ToArray();
        Assert.Null(PrivateLibrariesHelper.Add(full, Guid.NewGuid()));
        Assert.Same(full, PrivateLibrariesHelper.Add(full, full[3]));
    }

    [Fact]
    public void Remove_DropsOnlyThatLibrary()
    {
        Assert.Equal([_b], PrivateLibrariesHelper.Remove([_a, _b], _a));
        Assert.Equal([_a, _b], PrivateLibrariesHelper.Remove([_a, _b], Guid.NewGuid()));
    }
}
