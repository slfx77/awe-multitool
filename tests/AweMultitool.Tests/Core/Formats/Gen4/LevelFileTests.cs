using System.Buffers.Binary;
using System.Text;
using AweMultitool.Core.Formats.Gen4;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Gen4;

public sealed class LevelFileTests
{
    [Fact]
    public void RejectsAnAnimationCountWhoseTailLengthWouldOverflow()
    {
        var data = BuildObjectLevel(0);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(926), 0x4000_0000);

        Assert.True(LevelFile.IsLevelFile(data));
        var level = LevelFile.Parse(data, "overflow");

        Assert.Empty(level.Objects);
        Assert.Equal(40, level.BytesConsumed);
        Assert.False(level.IsComplete);
        Assert.Empty(level.WalkGrid);
    }

    [Fact]
    public void AcceptsAnAnimationCountWhoseTailFitsBeforeTheGrid()
    {
        var data = BuildObjectLevel(1);

        var level = LevelFile.Parse(data, "one-animation");

        var entity = Assert.Single(level.Objects);
        Assert.Equal(1, entity.AnimCount);
        Assert.Equal(824, entity.TailLength);
        Assert.True(level.IsComplete);
        Assert.Equal(LevelDocument.WalkGridBytes, level.WalkGrid.Length);
    }

    private static byte[] BuildObjectLevel(uint animationCount)
    {
        const int headerLength = 40;
        const int objectPrefix = 174;
        const int objectTailBase = 756;
        const int animationStride = 68;
        const int trailerLength = 1;
        const int animationCountInTail = 712;

        var tailLength = checked(objectTailBase + ((int)animationCount * animationStride));
        var data = new byte[
            headerLength + objectPrefix + tailLength + trailerLength + LevelDocument.WalkGridBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(data, LevelDocument.FormatVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(36), 1);

        var objectStart = headerLength;
        Encoding.ASCII.GetBytes("IA3D", data.AsSpan(objectStart));
        Encoding.ASCII.GetBytes(
            "CGAMEOBJECT_C3DOBJECT", data.AsSpan(objectStart + 4));
        Encoding.ASCII.GetBytes("synthetic", data.AsSpan(objectStart + 4 + 128));

        var tailStart = objectStart + objectPrefix;
        BinaryPrimitives.WriteUInt32LittleEndian(
            data.AsSpan(tailStart + animationCountInTail), animationCount);
        data[tailStart + tailLength] = 0x01;
        return data;
    }
}
