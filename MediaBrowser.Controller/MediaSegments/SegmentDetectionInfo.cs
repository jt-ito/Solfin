namespace MediaBrowser.Controller.MediaSegments;

/// <summary>
/// What is known about the detection of intros and credits outside of the code that does it.
/// </summary>
public static class SegmentDetectionInfo
{
    /// <summary>
    /// The name of the media segment provider that detects intros and credits. It is off in a library until it is
    /// turned on there (see <c>LibraryOptions.EnabledMediaSegmentProviders</c>); no other provider is affected.
    /// </summary>
    public const string ProviderName = "Intro and credits detection";
}
