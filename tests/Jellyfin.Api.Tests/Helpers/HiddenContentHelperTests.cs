using System;
using System.Linq;
using Jellyfin.Api.Helpers;
using Xunit;

namespace Jellyfin.Api.Tests.Helpers;

public class HiddenContentHelperTests
{
    [Theory]
    [InlineData("1234", true)]
    [InlineData("12345678", true)]
    [InlineData("123", false)]
    [InlineData("123456789", false)]
    [InlineData("12a4", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsValidPin_AcceptsOnlyFourToEightDigits(string? pin, bool expected)
    {
        Assert.Equal(expected, HiddenContentHelper.IsValidPin(pin));
    }

    [Fact]
    public void VerifyPin_AcceptsTheRightPinOnly()
    {
        var stored = HiddenContentHelper.HashPin("4821");

        Assert.True(HiddenContentHelper.VerifyPin("4821", stored));
        Assert.False(HiddenContentHelper.VerifyPin("4822", stored));
        Assert.False(HiddenContentHelper.VerifyPin(null, stored));
        Assert.False(HiddenContentHelper.VerifyPin("4821", "not a stored hash"));
    }

    [Fact]
    public void HashPin_DoesNotContainThePinAndDiffersEachTime()
    {
        var first = HiddenContentHelper.HashPin("4821");
        var second = HiddenContentHelper.HashPin("4821");

        Assert.DoesNotContain("4821", first, StringComparison.Ordinal);
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void Add_AddsOnceAndStopsWhenFull()
    {
        var id = Guid.NewGuid();
        var one = HiddenContentHelper.Add([], id);

        Assert.Equal([id], one!);
        Assert.Equal([id], HiddenContentHelper.Add(one!, id)!);

        var full = Enumerable.Range(0, HiddenContentHelper.MaxItems).Select(_ => Guid.NewGuid()).ToArray();
        Assert.Null(HiddenContentHelper.Add(full, Guid.NewGuid()));
        Assert.NotNull(HiddenContentHelper.Add(full, full[0]));
    }

    [Fact]
    public void RecordAttempt_LocksOutAfterFiveWrongPinsAndClearsOnSuccess()
    {
        var user = Guid.NewGuid();
        Assert.False(HiddenContentHelper.IsLockedOut(user));

        for (var i = 0; i < 4; i++)
        {
            HiddenContentHelper.RecordAttempt(user, false);
        }

        Assert.False(HiddenContentHelper.IsLockedOut(user));
        HiddenContentHelper.RecordAttempt(user, false);
        Assert.True(HiddenContentHelper.IsLockedOut(user));

        HiddenContentHelper.RecordAttempt(user, true);
        Assert.False(HiddenContentHelper.IsLockedOut(user));
    }
}
