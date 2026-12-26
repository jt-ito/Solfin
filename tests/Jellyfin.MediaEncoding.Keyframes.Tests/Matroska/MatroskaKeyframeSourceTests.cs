using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Threading;
using Xunit;

namespace Jellyfin.MediaEncoding.Keyframes.Matroska;

public sealed class MatroskaKeyframeSourceTests : IDisposable
{
    private const byte KeyFrame = 0x80;

    private readonly string _path = Path.GetTempFileName();

    public void Dispose() => File.Delete(_path);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CopyTo_KeyframeEveryFourSeconds_WritesOnePerInterval(bool withRelativePosition)
    {
        File.WriteAllBytes(_path, CreateFile(10, 4, withRelativePosition));

        using var source = MatroskaKeyframeSource.TryOpen(_path, 1, TimeSpan.FromSeconds(10));
        Assert.NotNull(source);
        Assert.False(source.IsSparse);
        using var output = new MemoryStream();
        source.CopyTo(output, CancellationToken.None);

        // The last ones before 5, 15, 25 and 35 seconds, and the last one of all
        var bytes = output.ToArray();
        Assert.Equal([1, 3, 6, 8, 9], Enumerable.Range(0, 10).Where(i => bytes.AsSpan().IndexOf(Frame(i, true)) >= 0));
        Assert.Equal(-1, bytes.AsSpan().IndexOf(Frame(1, false)));
    }

    [Fact]
    public void TryOpen_SecondListOfPositionsAtTheEnd_IsFollowed()
    {
        var file = CreateFile(10, 4, true, true);
        File.WriteAllBytes(_path, file);

        using var source = MatroskaKeyframeSource.TryOpen(_path, 1, TimeSpan.FromSeconds(10));
        Assert.NotNull(source);
    }

    [Fact]
    public void TryOpen_KeyframesFarApart_IsSparse()
    {
        File.WriteAllBytes(_path, CreateFile(5, 60, true));

        using var source = MatroskaKeyframeSource.TryOpen(_path, 1, TimeSpan.FromSeconds(10));
        Assert.True(source?.IsSparse);
    }

    [Fact]
    public void TryOpen_NotUsable_ReturnsNull()
    {
        var file = CreateFile(5, 4, true);
        File.WriteAllBytes(_path, file);
        Assert.Null(MatroskaKeyframeSource.TryOpen(_path, 0, TimeSpan.FromSeconds(10))); // The audio track

        for (var length = 0; length < file.Length; length++)
        {
            File.WriteAllBytes(_path, file[..length]);
            Assert.Null(MatroskaKeyframeSource.TryOpen(_path, 1, TimeSpan.FromSeconds(10)));
        }
    }

    [Fact]
    public void Read_DamagedFile_DoesNotHang()
    {
        var file = CreateFile(3, 4, true);
        for (var i = 0; i < file.Length; i++)
        {
            var damaged = (byte[])file.Clone();
            damaged[i] ^= 0xFF;
            File.WriteAllBytes(_path, damaged);
            using var source = MatroskaKeyframeSource.TryOpen(_path, 1, TimeSpan.FromSeconds(10));
            var error = Record.Exception(() => source?.CopyTo(Stream.Null, CancellationToken.None));
            Assert.True(error is null or IOException or InvalidDataException or IndexOutOfRangeException, error?.ToString());
        }
    }

    private static byte[] CreateFile(int clusters, int seconds, bool withRelativePosition, bool withSecondSeekHead = false)
    {
        var info = Element(0x1549A966, Element(0x2AD7B1, Number(1_000_000)));
        var tracks = Element(
            0x1654AE6B,
            [.. Element(0xAE, [.. Element(0xD7, [1]), .. Element(0x83, [2])]), .. Element(0xAE, [.. Element(0xD7, [2]), .. Element(0x83, [1])])]);

        // With a checksum in front, as some programs write it
        byte[] SeekHead(uint id, long position) => Element(
            0x114D9B74,
            [.. Element(0xBF, [0x12, 0x34, 0x56, 0x78]), .. Element(0x4DBB, [.. Element(0x53AB, Number(id)[4..]), .. Element(0x53AC, Number(position))])]);

        byte[] body = [.. SeekHead(0, 0), .. info, .. tracks];
        byte[] index = [];
        for (var i = 0; i < clusters; i++)
        {
            var timestamp = Element(0xE7, Number(i * seconds * 1000));
            var audio = Element(0xA3, [0x81, 0, 0, KeyFrame, 0xAA]);
            var relative = withRelativePosition ? Element(0xF0, Number(timestamp.Length + audio.Length)) : [];
            index = [.. index, .. Element(0xBB, [.. Element(0xB3, Number(i * seconds * 1000)), .. Element(0xB7, [.. Element(0xF7, [2]), .. Element(0xF1, Number(body.Length)), .. relative])])];
            body = [.. body, .. Element(0x1F43B675, [.. timestamp, .. audio, .. Frame(i, true), .. Frame(i, false)])];
        }

        var cues = Element(0x1C53BB6B, index);
        body = withSecondSeekHead
            ? [.. SeekHead(0x114D9B74, body.Length + cues.Length), .. body[SeekHead(0, 0).Length..], .. cues, .. SeekHead(0x1C53BB6B, body.Length)]
            : [.. SeekHead(0x1C53BB6B, body.Length), .. body[SeekHead(0, 0).Length..], .. cues];
        return [.. Element(0x1A45DFA3, []), .. Element(0x18538067, body)];
    }

    private static byte[] Frame(int index, bool isKeyframe)
        => Element(0xA3, [0x82, 0, 0, isKeyframe ? KeyFrame : (byte)0, 0xF0, (byte)index, 0xF0]);

    private static byte[] Element(uint id, byte[] content)
    {
        var idBytes = Number(id).SkipWhile(i => i == 0).ToArray();
        var size = Number(content.Length);
        size[0] = 1;
        return [.. idBytes, .. size, .. content];
    }

    private static byte[] Number(long value)
    {
        var bytes = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(bytes, value);
        return bytes;
    }
}
