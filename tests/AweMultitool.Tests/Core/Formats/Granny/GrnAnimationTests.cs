using System.Buffers.Binary;
using AweMultitool.Core.Formats.Granny;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Granny;

public sealed class GrnAnimationTests
{
    [Fact]
    public void TrackPayloadLengthDoesNotOverflowTheOldPositiveIntBoundary()
    {
        const uint PositionCount = 134_217_728;

        Assert.Equal(2_147_483_700L, GrnAnimation.TrackPayloadLength(PositionCount, 0, 0));
    }

    [Fact]
    public void OversizedTrackCountsAreRejectedWithoutIntegerOverflow()
    {
        var payload = new byte[13 * 4];
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(6 * 4), uint.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(7 * 4), uint.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(8 * 4), uint.MaxValue);
        var track = new GrannyRecord { Tag = 0xca5e1204, Payload = payload, DescendantCount = 0 };
        var file = new GrannyFile
        {
            Name = "bad-counts.grn",
            Sections =
            [
                new GrannySection
                {
                    Tag = GrannyFile.BodySectionTag,
                    Records = [track],
                },
            ],
        };

        Assert.Null(GrnAnimation.Decode(file, "bad-counts"));
    }
}
