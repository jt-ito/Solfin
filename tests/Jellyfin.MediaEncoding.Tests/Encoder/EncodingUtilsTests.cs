using MediaBrowser.Common.Configuration;
using MediaBrowser.MediaEncoding.Encoder;
using MediaBrowser.Model.MediaInfo;
using Xunit;

namespace Jellyfin.MediaEncoding.Tests.Encoder;

public class EncodingUtilsTests
{
    [Theory]
    [InlineData(MediaProtocol.Http)]
    [InlineData(MediaProtocol.File)]
    public void GetInputArgument_QuoteInAddress_CannotAddArguments(MediaProtocol protocol)
    {
        // The address comes from a .strm file, which anyone who can add media can write
        const string Expected = "\"http://host/a\\\" -y /tmp/evil\"";

        Assert.Equal(Expected, EncodingUtils.GetInputArgument("file", "http://host/a\" -y /tmp/evil", protocol));
        Assert.Equal(Expected, EncodingUtils.GetInputArgument("file", ["http://host/a\" -y /tmp/evil"], protocol));
    }

    [Theory]
    [InlineData("/t/0123456789abcdef0123456789abcdef.m3u8", true)]
    [InlineData("/t/0123456789abcdef0123456789abcdef12.ts", true)]
    [InlineData("/t/0123456789abcdef0123456789abcdef-1.mp4", true)]
    [InlineData("/t/0123456789abcdef0123456789abcdef3.ts.tmp", true)]
    [InlineData("/media/Movie (2020).mkv", false)]
    [InlineData("/media/0123456789abcdef0123456789abcdef my film.mkv", false)]
    [InlineData("/media/.jellyfin-transcode", false)]
    public void IsTranscodeFile_OnlyTheServersOwnNames(string path, bool expected)
    {
        Assert.Equal(expected, EncodingConfigurationExtensions.IsTranscodeFile(path));
    }
}
