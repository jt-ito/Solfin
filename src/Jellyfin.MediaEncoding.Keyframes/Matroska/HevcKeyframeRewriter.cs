using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace Jellyfin.MediaEncoding.Keyframes.Matroska;

/// <summary>
/// Makes the key frames of an HEVC video stand on their own. Most are numbered on from the ones before, so with those
/// left out decoders give them back in the wrong order, and drop one that has the same number as the last.
/// </summary>
internal sealed class HevcKeyframeRewriter
{
    // Clean random access: continues the numbering. Broken link access: the same thing, but starts over.
    private const int CleanRandomAccess = 21;
    private const int BrokenLinkAccess = 16;
    private const int LastKeyframeType = 23;
    private const int Sps = 33;
    private const int Pps = 34;

    private readonly int _lengthSize;
    private readonly int _numberLength;
    private readonly bool _hasColourPlane;
    private readonly bool _hasOutputFlag;
    private readonly int _extraBits;
    private int _count;

    /// <summary>
    /// Initializes a new instance of the <see cref="HevcKeyframeRewriter"/> class.
    /// </summary>
    /// <param name="configuration">The decoder configuration record of the track.</param>
    public HevcKeyframeRewriter(ReadOnlySpan<byte> configuration)
    {
        _lengthSize = (configuration[21] & 3) + 1;
        var arrays = configuration[22];
        var rest = configuration[23..];
        for (var i = 0; i < arrays; i++)
        {
            var type = rest[0] & 0x3F;
            var count = BinaryPrimitives.ReadUInt16BigEndian(rest[1..]);
            rest = rest[3..];
            for (var j = 0; j < count; j++)
            {
                var length = BinaryPrimitives.ReadUInt16BigEndian(rest);
                var bits = new BitReader(Unescape(rest.Slice(4, length - 2)));
                rest = rest[(2 + length)..];
                if (type == Sps)
                {
                    (_numberLength, _hasColourPlane) = ReadSps(ref bits);
                }
                else if (type == Pps)
                {
                    bits.ReadExpGolomb(); // Id
                    bits.ReadExpGolomb(); // Id of the SPS
                    bits.Skip(1);
                    _hasOutputFlag = bits.Read(1) == 1;
                    _extraBits = bits.Read(3);
                }
            }
        }

        if (_numberLength == 0)
        {
            throw new InvalidDataException("No SPS in the configuration.");
        }
    }

    /// <summary>
    /// Changes a frame in place.
    /// </summary>
    /// <param name="frame">The frame.</param>
    public void Rewrite(Span<byte> frame)
    {
        // Any number will do that the frames just before it do not have
        var number = (_count++ % 8) + 1;
        while (frame.Length > _lengthSize)
        {
            var length = 0;
            foreach (var part in frame[.._lengthSize])
            {
                length = (length << 8) | part;
            }

            var unit = frame.Slice(_lengthSize, length);
            frame = frame[(_lengthSize + length)..];
            var type = (unit[0] >> 1) & 0x3F;
            if (type is < BrokenLinkAccess or > LastKeyframeType)
            {
                continue;
            }

            if (type == CleanRandomAccess)
            {
                unit[0] = (byte)((unit[0] & 0x81) | (BrokenLinkAccess << 1));
            }

            // Those that start over by definition (19 and 20) have no number, and the first slice counts for the others
            if (type is not (19 or 20) && (unit[2] & 0x80) != 0)
            {
                WriteNumber(unit[2..], number);
            }
        }
    }

    private void WriteNumber(Span<byte> slice, int number)
    {
        var bits = new BitReader(slice);
        bits.Skip(2);
        bits.ReadExpGolomb(); // Id of the PPS
        bits.Skip(_extraBits);
        bits.ReadExpGolomb(); // Slice type
        bits.Skip((_hasOutputFlag ? 1 : 0) + (_hasColourPlane ? 2 : 0));
        for (var i = 0; i < _numberLength; i++)
        {
            var position = bits.Position + i;
            var mask = (byte)(0x80 >> (position % 8));
            var isSet = ((number >> (_numberLength - 1 - i)) & 1) == 1;
            slice[position / 8] = (byte)(isSet ? slice[position / 8] | mask : slice[position / 8] & ~mask);
        }
    }

    private static (int NumberLength, bool HasColourPlane) ReadSps(ref BitReader bits)
    {
        bits.Skip(4);
        var subLayers = bits.Read(3);
        bits.Skip(1 + 96); // Profile and level
        var subLayerBits = 0;
        for (var i = 0; i < subLayers; i++)
        {
            subLayerBits += (bits.Read(1) * 88) + (bits.Read(1) * 8);
        }

        bits.Skip(subLayerBits + (subLayers > 0 ? 2 * (8 - subLayers) : 0));
        bits.ReadExpGolomb(); // Id
        var hasColourPlane = bits.ReadExpGolomb() == 3 && bits.Read(1) == 1;
        bits.ReadExpGolomb(); // Width
        bits.ReadExpGolomb(); // Height
        if (bits.Read(1) == 1)
        {
            for (var i = 0; i < 4; i++)
            {
                bits.ReadExpGolomb(); // Cropping
            }
        }

        bits.ReadExpGolomb(); // Bit depths
        bits.ReadExpGolomb();
        var numberLength = bits.ReadExpGolomb() + 4;
        return numberLength <= 16 ? (numberLength, hasColourPlane) : throw new InvalidDataException("Invalid SPS.");
    }

    // A 3 is put in after two zeros, so that nothing looks like the start of a unit
    private static byte[] Unescape(ReadOnlySpan<byte> data)
    {
        var result = new List<byte>(data.Length);
        var zeros = 0;
        foreach (var value in data)
        {
            if (zeros >= 2 && value == 3)
            {
                zeros = 0;
                continue;
            }

            zeros = value == 0 ? zeros + 1 : 0;
            result.Add(value);
        }

        return [.. result];
    }

    private ref struct BitReader(ReadOnlySpan<byte> data)
    {
        private readonly ReadOnlySpan<byte> _data = data;

        public int Position { get; private set; }

        public void Skip(int count) => Position += count;

        public int Read(int count)
        {
            var value = 0;
            for (; count > 0; count--, Position++)
            {
                value = (value << 1) | ((_data[Position / 8] >> (7 - (Position % 8))) & 1);
            }

            return value;
        }

        public int ReadExpGolomb()
        {
            var zeros = 0;
            while (Read(1) == 0)
            {
                zeros++;
            }

            return zeros < 31 ? (1 << zeros) - 1 + Read(zeros) : throw new InvalidDataException("Invalid number.");
        }
    }
}
