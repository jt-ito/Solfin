using System;
using System.Threading;
using MediaBrowser.Controller.IO;

namespace Emby.Server.Implementations.Library.Segments;

/// <summary>
/// How much is done at the same time by all the seasons that are analyzed. The disk, the processor and the graphics card each
/// have their own limit, and work that waits for one of them does not keep the others from being used.
/// </summary>
internal sealed class AnalysisLimits : IDisposable
{
    // A card decodes one after the other anyway; a second one is there so that it does not wait
    private const int OnCard = 2;

    /// <summary>
    /// Initializes a new instance of the <see cref="AnalysisLimits"/> class.
    /// </summary>
    /// <param name="files">How many files are read from the disk at the same time.</param>
    /// <param name="decoders">How many are decoded by the processor at the same time.</param>
    /// <param name="card">Whether the graphics card decodes the pictures.</param>
    public AnalysisLimits(int files, int decoders, bool card)
    {
        Files = MachineLimits.ReadTurns(files);
        Decoders = new(decoders);
        Pictures = card ? new(OnCard) : Decoders;
        Listening = new(files);

        // A little is read ahead, so that the disk and what decodes do not wait for each other
        SoundInLine = new(files + Math.Max(1, decoders / 2));
        PicturesInLine = new(files + (card ? OnCard : decoders));
    }

    /// <summary>
    /// Gets what limits how many files are read from the disk, also by other tasks.
    /// </summary>
    public SemaphoreSlim Files { get; }

    /// <summary>
    /// Gets what limits how much the processor decodes and compares.
    /// </summary>
    public SemaphoreSlim Decoders { get; }

    /// <summary>
    /// Gets what limits how many stretches of pictures are decoded.
    /// </summary>
    public SemaphoreSlim Pictures { get; }

    /// <summary>
    /// Gets what limits how many seasons are listened to, which mostly waits for the disk. When all of them take turns they are
    /// done together, and then they all wait for the pictures, which hardly need the disk, instead of doing both at once.
    /// </summary>
    public SemaphoreSlim Listening { get; }

    /// <summary>
    /// Gets what limits how much sound is in memory: being read, waiting to be decoded or decoded.
    /// </summary>
    public SemaphoreSlim SoundInLine { get; }

    /// <summary>
    /// Gets the same for everything but sound.
    /// </summary>
    public SemaphoreSlim PicturesInLine { get; }

    /// <inheritdoc />
    public void Dispose()
    {
        Decoders.Dispose();
        Pictures.Dispose();
        Listening.Dispose();
        SoundInLine.Dispose();
        PicturesInLine.Dispose();
    }
}
