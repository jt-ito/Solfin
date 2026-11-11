using System;
using System.Linq;
using Jellyfin.Api.Helpers;
using Xunit;

namespace Jellyfin.Api.Tests.Helpers;

public class CustomizationHelperTests
{
    private static readonly Guid _item = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid _other = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public void ParseMenuLinks_KeepsGoodLinesAndDropsBadOnes()
    {
        const string text = "Wiki | https://wiki.example/home | menu_book\r\n"
            + "No icon | http://10.0.0.5:8080\n"
            + "Script | javascript:alert(1) | link\n"
            + "Creds | https://user:pw@example.com\n"
            + "Bad icon | https://example.com | a b!\n"
            + "just a name\n"
            + " | https://example.com\n";

        var links = CustomizationHelper.ParseMenuLinks(text);
        Assert.Equal(["Wiki", "No icon", "Bad icon"], links.Select(l => l.Name));
        Assert.Equal("menu_book", links[0].Icon);
        Assert.Equal("link", links[1].Icon);
        Assert.Equal("link", links[2].Icon);
        Assert.Equal("http://10.0.0.5:8080/", links[1].Url);
    }

    [Fact]
    public void ParseMenuLinks_CapsTheCountAndSurvivesNothing()
    {
        var many = string.Join('\n', Enumerable.Range(0, 40).Select(i => $"L{i} | https://example.com/{i}"));
        Assert.Equal(CustomizationHelper.MaxMenuLinks, CustomizationHelper.ParseMenuLinks(many).Count);
        Assert.Empty(CustomizationHelper.ParseMenuLinks(null));
        Assert.Empty(CustomizationHelper.ParseMenuLinks(string.Empty));
    }

    [Fact]
    public void Bookmarks_AreAddedSortedPerItemAndRemoved()
    {
        string[] stored = [];
        stored = CustomizationHelper.Add(stored, _item, 300)!;
        stored = CustomizationHelper.Add(stored, _item, 60)!;
        stored = CustomizationHelper.Add(stored, _other, 5)!;
        stored = CustomizationHelper.Add(stored, _item, 60)!;

        Assert.Equal([60, 300], CustomizationHelper.GetBookmarks(stored, _item).Select(b => b.Seconds));
        Assert.Equal([5], CustomizationHelper.GetBookmarks(stored, _other).Select(b => b.Seconds));
        Assert.Equal(3, stored.Length);

        stored = CustomizationHelper.Remove(stored, _item, 60);
        Assert.Equal([300], CustomizationHelper.GetBookmarks(stored, _item).Select(b => b.Seconds));
        Assert.Equal([5], CustomizationHelper.GetBookmarks(stored, _other).Select(b => b.Seconds));
    }

    [Fact]
    public void Add_RefusesOutOfRangeAndFullLists()
    {
        Assert.Null(CustomizationHelper.Add([], _item, -1));
        Assert.Null(CustomizationHelper.Add([], _item, CustomizationHelper.MaxSeconds + 1));

        var full = Enumerable.Range(0, CustomizationHelper.MaxBookmarksPerItem).Aggregate(Array.Empty<string>(), (s, i) => CustomizationHelper.Add(s, _item, i)!);
        Assert.Null(CustomizationHelper.Add(full, _item, 9999));
        Assert.NotNull(CustomizationHelper.Add(full, _other, 9999));
        Assert.NotNull(CustomizationHelper.Add(full, _item, 3));
    }

    [Fact]
    public void Labels_AreKeptEscapedTrimmedAndChangeable()
    {
        var stored = CustomizationHelper.Add([], _item, 90, "  Fight: part 1, the good bit  ")!;
        Assert.DoesNotContain(',', stored[0]);
        Assert.Equal("Fight: part 1, the good bit", CustomizationHelper.GetBookmarks(stored, _item)[0].Label);

        stored = CustomizationHelper.Add(stored, _item, 90, "Renamed")!;
        Assert.Single(stored);
        Assert.Equal("Renamed", CustomizationHelper.GetBookmarks(stored, _item)[0].Label);

        stored = CustomizationHelper.Add(stored, _item, 90)!;
        Assert.Null(CustomizationHelper.GetBookmarks(stored, _item)[0].Label);

        var longLabel = CustomizationHelper.Add([], _item, 1, new string('x', 200))!;
        Assert.Equal(CustomizationHelper.MaxLabelLength, CustomizationHelper.GetBookmarks(longLabel, _item)[0].Label!.Length);
        Assert.Empty(CustomizationHelper.Remove(longLabel, _item, 1));
    }

    [Fact]
    public void ParseAll_ReadsOldEntriesAndSkipsJunk()
    {
        var all = CustomizationHelper.ParseAll([_item.ToString("N") + ":42", "garbage", "11:22", _other.ToString("N") + ":x"]);
        var one = Assert.Single(all);
        Assert.Equal((_item, 42, (string?)null), one);
    }
}
