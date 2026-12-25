using System;
using Xunit;

namespace Jellyfin.MediaEncoding.Keyframes.Matroska;

public class HevcKeyframeRewriterTests
{
    // Made by x265, 10 bit with an open GOP
    private const string Configuration = "0102200000009000000000003cf000fcfdfafa00000f03200001001840010c01ffff02200000030090000003000003003c959809210001002a42010102200000030090000003000003003ca00a080b9f6d96566924caf0168080000003008000000c8422000100074401c172b46240";

    [Fact]
    public void Rewrite_KeyframesNumberedOn_StartOver()
    {
        var rewriter = new HevcKeyframeRewriter(Convert.FromHexString(Configuration));

        // Numbers 50 and 100 become 1 and 2, the type 21 becomes 16, and what is not a key frame stays
        Assert.Equal("000000034E01010000000A2001AC048590889C658A", Rewrite("000000034E01010000000A2A01ACC88590889C658A"));
        Assert.Equal("0000000A2001AC085B22271862AA", Rewrite("0000000A2A01AD905B22271862AA"));

        // Always starts over, so it has no number
        Assert.Equal("0000000A2801AD905B22271862AA", Rewrite("0000000A2801AD905B22271862AA"));

        string Rewrite(string frame)
        {
            var bytes = Convert.FromHexString(frame);
            rewriter.Rewrite(bytes);
            return Convert.ToHexString(bytes);
        }
    }
}
