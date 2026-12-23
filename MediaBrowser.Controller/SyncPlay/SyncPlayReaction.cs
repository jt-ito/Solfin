using System.Collections.Generic;

namespace MediaBrowser.Controller.SyncPlay;

/// <summary>
/// Reactions the members of a SyncPlay group can show each other.
/// </summary>
public static class SyncPlayReaction
{
    /// <summary>
    /// The header of the message that carries a reaction, by which clients tell it from other messages.
    /// </summary>
    public const string Header = "SyncPlayReaction";

    /// <summary>
    /// Gets the reactions that may be sent; anything else is refused, so the feature cannot carry free text.
    /// </summary>
    public static IReadOnlyList<string> Allowed { get; } = ["👍", "❤️", "😂", "😮", "😢", "👏", "🔥", "🎉"];
}
