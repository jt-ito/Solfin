using System.Collections.Generic;
using System.Linq;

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

    // The ones that come in skin tones, and the five tones, which are written right behind the emoji
    private static readonly string[] _hands = ["👍", "👎", "👏", "💪", "🖕"];
    private static readonly string[] _tones = ["\U0001F3FB", "\U0001F3FC", "\U0001F3FD", "\U0001F3FE", "\U0001F3FF"];

    /// <summary>
    /// Gets the reactions that may be sent; anything else is refused, so the feature cannot carry free text.
    /// </summary>
    public static IReadOnlyList<string> Allowed { get; } =
    [
        .. _hands,
        .. _hands.SelectMany(hand => _tones.Select(tone => hand + tone)),
        "❤️", "🔥", "🎉", "😂", "😭", "😢", "😮", "😱", "🤬", "🥱", "😴"
    ];
}
