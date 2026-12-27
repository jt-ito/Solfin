using System.Linq;
using MediaBrowser.Controller.SyncPlay;
using Xunit;

namespace Jellyfin.Controller.Tests;

public class SyncPlayReactionTests
{
    [Theory]
    [InlineData("👍", true)]
    [InlineData("🖕🏿", true)]
    [InlineData("💪🏻", true)]
    [InlineData("🤬", true)]
    [InlineData("🔥🏽", false)] // has no skin
    [InlineData("👍🏽🏽", false)]
    [InlineData("🏽", false)]
    [InlineData("hello", false)]
    public void Allowed_OnlyKnownReactions(string emoji, bool allowed)
        => Assert.Equal(allowed, SyncPlayReaction.Allowed.Contains(emoji));
}
