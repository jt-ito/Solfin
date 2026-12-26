using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace Jellyfin.MediaEncoding.Keyframes.Matroska;

/// <summary>
/// Reads one key frame per interval out of a Matroska file and nothing else, by going straight to them through the
/// index of the file. ffmpeg has to read the whole file to get at them, which for a large one takes minutes.
/// </summary>
public sealed class MatroskaKeyframeSource : IDisposable
{
    // Files can come from anywhere: no index or frame that is worth reading comes near these
    private const int MaxElementSize = 128 * 1024 * 1024;

    private const uint EbmlHeader = 0x1A45DFA3;
    private const uint Seek = 0x4DBB;
    private const uint SeekId = 0x53AB;
    private const uint SeekPosition = 0x53AC;
    private const uint CueClusterPosition = 0xF1;
    private const uint CueRelativePosition = 0xF0;
    private const uint Cluster = 0x1F43B675;
    private const uint ClusterTimestamp = 0xE7;
    private const uint SimpleBlock = 0xA3;
    private const uint BlockGroup = 0xA0;
    private const uint Block = 0xA1;
    private const uint CodecId = 0x86;
    private const uint CodecPrivate = 0x63A2;

    private readonly FileStream _file;
    private readonly byte[] _header;
    private readonly long _segmentStart;
    private readonly ulong _track;
    private readonly List<Cue> _cues;
    private readonly HevcKeyframeRewriter? _rewriter;

    private MatroskaKeyframeSource(FileStream file, byte[] header, long segmentStart, ulong track, List<Cue> cues, HevcKeyframeRewriter? rewriter, bool isSparse)
    {
        _file = file;
        _header = header;
        _segmentStart = segmentStart;
        _track = track;
        _cues = cues;
        _rewriter = rewriter;
        IsSparse = isSparse;
    }

    /// <summary>
    /// Gets a value indicating whether there are too few key frames for one per interval, or anything close to that.
    /// </summary>
    public bool IsSparse { get; }

    /// <summary>
    /// Opens a file.
    /// </summary>
    /// <param name="path">The path of the file.</param>
    /// <param name="trackIndex">The index of the video track.</param>
    /// <param name="interval">The time from one image to the next.</param>
    /// <returns>The source, or <c>null</c> if the file is not Matroska or has no usable index.</returns>
    public static MatroskaKeyframeSource? TryOpen(string path, int trackIndex, TimeSpan interval)
    {
        FileStream? file = null;
        try
        {
            file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.RandomAccess);
            var source = Open(file, trackIndex, interval);
            file = null;
            return source;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            return null;
        }
        finally
        {
            file?.Dispose();
        }
    }

    /// <summary>
    /// Writes a Matroska file that has only the key frames in it.
    /// </summary>
    /// <param name="output">The stream to write to.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public void CopyTo(Stream output, CancellationToken cancellationToken)
    {
        output.Write(_header);
        foreach (var cue in _cues)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var cluster = ReadHead(_segmentStart + cue.Cluster);
            if (cluster.Id != Cluster)
            {
                throw new InvalidDataException("The index does not point to a cluster.");
            }

            var (timestamp, element, block) = FindKeyframe(cluster, cue.Block);
            var frame = ReadElement(element);
            if (_rewriter is not null)
            {
                var content = frame.AsSpan((int)(block.Start - element.Position), (int)(block.End - block.Start));
                var (_, trackLength) = ReadNumber(content, false);
                _rewriter.Rewrite(content[(trackLength + 3)..]);
            }

            output.Write(WriteHead(Cluster, 10 + frame.Length));
            output.Write([(byte)ClusterTimestamp, 0x88]);
            WriteNumber(output, timestamp);
            output.Write(frame);
        }
    }

    /// <inheritdoc />
    public void Dispose() => _file.Dispose();

    private static MatroskaKeyframeSource Open(FileStream file, int trackIndex, TimeSpan interval)
    {
        var ebml = ReadHead(file, 0);
        if (ebml.Id != EbmlHeader)
        {
            throw new InvalidDataException("Not a Matroska file.");
        }

        var segment = ReadHead(file, ebml.End);
        if (segment.Id != MatroskaConstants.SegmentContainer)
        {
            throw new InvalidDataException("Expected a segment.");
        }

        byte[]? info = null;
        byte[]? tracks = null;
        Element? cues = null;
        long? cuesPosition = null;
        for (var element = ReadHead(file, segment.Start); element.Id != Cluster; element = ReadHead(file, element.End))
        {
            switch (element.Id)
            {
                case (uint)MatroskaConstants.SeekHead:
                    cuesPosition ??= FindCues(file, segment.Start, element, true);
                    break;
                case (uint)MatroskaConstants.Info:
                    info = ReadElement(file, element);
                    break;
                case (uint)MatroskaConstants.Tracks:
                    tracks = ReadElement(file, element);
                    break;
                case (uint)MatroskaConstants.Cues:
                    cues = element;
                    break;
            }
        }

        if (cues is null && cuesPosition is not null)
        {
            cues = ReadHead(file, segment.Start + cuesPosition.Value);
        }

        if (info is null || tracks is null || cues is not { Id: (uint)MatroskaConstants.Cues })
        {
            throw new InvalidDataException("No index in the file.");
        }

        var (track, rewriter) = FindTrack(Unwrap(tracks), trackIndex);
        var scale = Find(Unwrap(info).Span, (uint)MatroskaConstants.TimestampScale) ?? 1_000_000;
        var all = ReadCues(ReadContent(file, cues.Value), track, scale);
        if (all.Count == 0)
        {
            throw new InvalidDataException("No key frames in the index.");
        }

        var wanted = PickPerInterval(all, interval);
        var header = new MemoryStream();
        header.Write(ReadElement(file, ebml));
        // Of unknown size, as when it is written live
        header.Write([0x18, 0x53, 0x80, 0x67, 0x01, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF]);
        header.Write(info);
        header.Write(tracks);

        return new MatroskaKeyframeSource(file, header.ToArray(), segment.Start, track, wanted, rewriter, wanted.Count * 2 < all[^1].Time / interval);
    }

    private static long? FindCues(FileStream file, long segmentStart, Element seekHead, bool canContinue)
    {
        long? next = null;
        foreach (var (id, seek) in Children(ReadContent(file, seekHead)))
        {
            // There can be a checksum among them
            if (id != Seek)
            {
                continue;
            }

            switch (Find(seek.Span, SeekId))
            {
                case MatroskaConstants.Cues:
                    return (long?)Find(seek.Span, SeekPosition);
                case MatroskaConstants.SeekHead:
                    next = (long?)Find(seek.Span, SeekPosition);
                    break;
            }
        }

        // Some files have only the place of a second list here, which is at their end. A third is not allowed.
        return canContinue && next is not null && ReadHead(file, segmentStart + next.Value) is { Id: (uint)MatroskaConstants.SeekHead } second
            ? FindCues(file, segmentStart, second, false)
            : null;
    }

    /// <summary>
    /// Picks what the fps filter of ffmpeg would show at each interval: the last frame before the middle of the next one.
    /// </summary>
    private static List<Cue> PickPerInterval(List<Cue> cues, TimeSpan interval)
    {
        var picked = new List<Cue>();
        for (var i = 0; i < cues.Count; i++)
        {
            if (i == cues.Count - 1 || Slot(cues[i]) != Slot(cues[i + 1]))
            {
                picked.Add(cues[i]);
            }
        }

        return picked;

        double Slot(Cue cue) => Math.Floor((cue.Time / interval) + 0.5);
    }

    private static List<Cue> ReadCues(ReadOnlyMemory<byte> content, ulong track, ulong scale)
    {
        var cues = new List<Cue>();
        foreach (var (id, point) in Children(content))
        {
            if (id != MatroskaConstants.CuePoint || Find(point.Span, (uint)MatroskaConstants.CueTime) is not { } time)
            {
                continue;
            }

            foreach (var (positionId, position) in Children(point))
            {
                if (positionId == MatroskaConstants.CueTrackPositions
                    && Find(position.Span, (uint)MatroskaConstants.CuePointTrackNumber) == track
                    && Find(position.Span, CueClusterPosition) is { } cluster)
                {
                    // The scale is in nanoseconds
                    cues.Add(new Cue(TimeSpan.FromMilliseconds(time * (scale / 1e6)), (long)cluster, (long?)Find(position.Span, CueRelativePosition)));
                }
            }
        }

        return cues;
    }

    private static (ulong Number, HevcKeyframeRewriter? Rewriter) FindTrack(ReadOnlyMemory<byte> tracks, int index)
    {
        foreach (var (id, track) in Children(tracks))
        {
            if (id == MatroskaConstants.TrackEntry && index-- == 0)
            {
                if (Find(track.Span, (uint)MatroskaConstants.TrackType) != MatroskaConstants.TrackTypeVideo)
                {
                    throw new InvalidDataException("Not a video track.");
                }

                var number = Find(track.Span, (uint)MatroskaConstants.TrackNumber) ?? throw new InvalidDataException("Track without a number.");
                ReadOnlyMemory<byte> codec = default;
                ReadOnlyMemory<byte> configuration = default;
                foreach (var (fieldId, field) in Children(track))
                {
                    codec = fieldId == CodecId ? field : codec;
                    configuration = fieldId == CodecPrivate ? field : configuration;
                }

                return (number, codec.Span.StartsWith("V_MPEGH/ISO/HEVC"u8) ? new HevcKeyframeRewriter(configuration.Span) : null);
            }
        }

        throw new InvalidDataException("Track not found.");
    }

    private (ulong Timestamp, Element Element, Element Block) FindKeyframe(Element cluster, long? relativePosition)
    {
        ulong? timestamp = null;
        for (var position = cluster.Start; position < cluster.End;)
        {
            var element = ReadHead(position);
            position = element.End;
            if (element.Id == ClusterTimestamp)
            {
                timestamp = ToNumber(ReadContent(_file, element).Span);
                if (relativePosition is not null)
                {
                    position = cluster.Start + relativePosition.Value;
                    relativePosition = null;
                }
            }
            else if (timestamp is not null && element.Id is SimpleBlock or BlockGroup)
            {
                var block = GetBlock(element);
                if (IsKeyframe(block))
                {
                    return (timestamp!.Value, element, block);
                }
            }
        }

        throw new InvalidDataException("No key frame where the index says there is one.");
    }

    private Element GetBlock(Element element)
    {
        for (var position = element.Start; element.Id == BlockGroup;)
        {
            var child = ReadHead(position);
            if (child.End > element.End)
            {
                throw new InvalidDataException("Invalid block.");
            }

            if (child.Id == Block)
            {
                return child;
            }

            position = child.End;
        }

        return element;
    }

    private bool IsKeyframe(Element block)
    {
        Span<byte> start = stackalloc byte[12];
        start = start[..ReadUpTo(_file, block.Start, start)];
        var (track, length) = ReadNumber(start, false);

        // The index names a block in a group as a key frame, the block itself does not say
        return track == _track && (block.Id == Block || (start[length + 2] & 0x80) != 0);
    }

    private Element ReadHead(long position) => ReadHead(_file, position);

    private byte[] ReadElement(Element element) => ReadElement(_file, element);

    private static Element ReadHead(FileStream file, long position)
    {
        Span<byte> buffer = stackalloc byte[12];
        buffer = buffer[..ReadUpTo(file, position, buffer)];
        var (id, idLength) = ReadNumber(buffer, true);
        var (size, sizeLength) = ReadNumber(buffer[idLength..], false);
        var start = position + idLength + sizeLength;

        // All ones is an unknown size. Only the segment, which goes on to the end of the file, can do without one.
        var isUnknown = size == (1UL << (7 * sizeLength)) - 1;
        if (id > uint.MaxValue || (id != MatroskaConstants.SegmentContainer && (isUnknown || size > (ulong)(file.Length - start))))
        {
            throw new InvalidDataException("Invalid element.");
        }

        return new Element((uint)id, position, start, id == MatroskaConstants.SegmentContainer ? file.Length : start + (long)size);
    }

    private static int ReadUpTo(FileStream file, long position, Span<byte> buffer)
    {
        // Positions come from the file too
        if (position < 0)
        {
            throw new InvalidDataException("Invalid position.");
        }

        file.Position = position;
        return file.ReadAtLeast(buffer, buffer.Length, false);
    }

    private static byte[] ReadElement(FileStream file, Element element)
    {
        if (element.End - element.Position > MaxElementSize)
        {
            throw new InvalidDataException("Element too large.");
        }

        var data = new byte[element.End - element.Position];
        file.Position = element.Position;
        file.ReadExactly(data);
        return data;
    }

    private static ReadOnlyMemory<byte> ReadContent(FileStream file, Element element)
        => ReadElement(file, element).AsMemory((int)(element.Start - element.Position));

    private static ReadOnlyMemory<byte> Unwrap(byte[] element)
    {
        var (_, idLength) = ReadNumber(element, true);
        var (_, sizeLength) = ReadNumber(element.AsSpan(idLength), false);
        return element.AsMemory(idLength + sizeLength);
    }

    private static IEnumerable<(uint Id, ReadOnlyMemory<byte> Content)> Children(ReadOnlyMemory<byte> content)
    {
        while (!content.IsEmpty)
        {
            var (id, idLength) = ReadNumber(content.Span, true);
            var (size, sizeLength) = ReadNumber(content.Span[idLength..], false);
            content = content[(idLength + sizeLength)..];
            var length = (int)Math.Min(size, int.MaxValue);
            yield return ((uint)id, content[..length]);
            content = content[length..];
        }
    }

    private static ulong? Find(ReadOnlySpan<byte> content, uint wanted)
    {
        while (!content.IsEmpty)
        {
            var (id, idLength) = ReadNumber(content, true);
            var (size, sizeLength) = ReadNumber(content[idLength..], false);
            content = content[(idLength + sizeLength)..];
            var length = (int)Math.Min(size, int.MaxValue);
            if (id == wanted)
            {
                return ToNumber(content[..length]);
            }

            content = content[length..];
        }

        return null;
    }

    private static ulong ToNumber(ReadOnlySpan<byte> content)
    {
        if (content.Length > 8)
        {
            throw new InvalidDataException("Number too large.");
        }

        var value = 0UL;
        foreach (var part in content)
        {
            value = (value << 8) | part;
        }

        return value;
    }

    // The number of leading zero bits says how many more bytes there are. An id keeps that marker, a size does not.
    private static (ulong Value, int Length) ReadNumber(ReadOnlySpan<byte> data, bool keepMarker)
    {
        var length = data.IsEmpty ? 9 : byte.LeadingZeroCount(data[0]) + 1;
        if (length > 8 || length > data.Length)
        {
            throw new InvalidDataException("Invalid number.");
        }

        var value = ToNumber(data[..length]);
        return (keepMarker ? value : value & ((1UL << (7 * length)) - 1), length);
    }

    private static byte[] WriteHead(uint id, long size)
    {
        var head = new byte[12];
        BinaryPrimitives.WriteUInt32BigEndian(head, id);
        BinaryPrimitives.WriteUInt64BigEndian(head.AsSpan(4), (ulong)size | (1UL << 56));
        return head;
    }

    private static void WriteNumber(Stream output, ulong value)
    {
        Span<byte> data = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(data, value);
        output.Write(data);
    }

    private readonly record struct Cue(TimeSpan Time, long Cluster, long? Block);

    private readonly record struct Element(uint Id, long Position, long Start, long End);
}
