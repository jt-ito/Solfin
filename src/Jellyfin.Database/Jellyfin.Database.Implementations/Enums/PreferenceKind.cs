namespace Jellyfin.Database.Implementations.Enums;

/// <summary>
/// The types of user preferences.
/// </summary>
public enum PreferenceKind
{
    /// <summary>
    /// A list of blocked tags.
    /// </summary>
    BlockedTags = 0,

    /// <summary>
    /// A list of blocked channels.
    /// </summary>
    BlockedChannels = 1,

    /// <summary>
    /// A list of blocked media folders.
    /// </summary>
    BlockedMediaFolders = 2,

    /// <summary>
    /// A list of enabled devices.
    /// </summary>
    EnabledDevices = 3,

    /// <summary>
    /// A list of enabled channels.
    /// </summary>
    EnabledChannels = 4,

    /// <summary>
    /// A list of enabled folders.
    /// </summary>
    EnabledFolders = 5,

    /// <summary>
    /// A list of folders to allow content deletion from.
    /// </summary>
    EnableContentDeletionFromFolders = 6,

    /// <summary>
    /// A list of latest items to exclude.
    /// </summary>
    LatestItemExcludes = 7,

    /// <summary>
    /// A list of media to exclude.
    /// </summary>
    MyMediaExcludes = 8,

    /// <summary>
    /// A list of grouped folders.
    /// </summary>
    GroupedFolders = 9,

    /// <summary>
    /// A list of unrated items to block.
    /// </summary>
    BlockUnratedItems = 10,

    /// <summary>
    /// A list of ordered views.
    /// </summary>
    OrderedViews = 11,

    /// <summary>
    /// A list of allowed tags.
    /// </summary>
    AllowedTags = 12,

    /// <summary>
    /// Set (to any value) when playback should not be recorded in the user's watch history.
    /// </summary>
    DisableWatchHistory = 13,

    /// <summary>
    /// The ids of items the user has hidden from lists, separated by commas.
    /// </summary>
    HiddenContent = 14,

    /// <summary>
    /// The salted hash of the PIN that protects the hidden content list.
    /// </summary>
    HiddenContentPin = 15,

    /// <summary>
    /// Set (to any value) when the user does not want what they watch to show in the household activity feed.
    /// </summary>
    HideActivity = 16,

    /// <summary>
    /// The user's bookmarks in videos, as item id and second pairs like 0a1b...:3600, separated by commas.
    /// </summary>
    Bookmarks = 17,

    /// <summary>
    /// The ids of the libraries the user hid behind their PIN, separated by commas.
    /// </summary>
    PrivateLibraries = 18
}
