using System.Buffers.Binary;
using System.Text;
using AweMultitool.Core.Formats.Scene;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Scene;

public sealed class SceneFileTests
{
    [Fact]
    public void Generation3DoneSentinelIsConsumedButIsNotARecord()
    {
        var scene = SceneFile.Parse(BuildGeneration3(), "empty.sb4");

        Assert.True(scene.IsComplete);
        Assert.True(scene.HasTerminator);
        Assert.Equal(scene.Length, scene.BytesConsumed);
        Assert.Equal(["CAMR"], scene.Records.Select(static record => record.Code));
    }

    [Fact]
    public void Generation3WithoutDoneIsNotComplete()
    {
        var data = BuildGeneration3();
        Array.Resize(ref data, data.Length - 4);

        var scene = SceneFile.Parse(data, "truncated.sb4");

        Assert.False(scene.HasTerminator);
        Assert.False(scene.IsComplete);
        Assert.Equal(scene.Length, scene.BytesConsumed);
    }

    [Fact]
    public void MusicWordStatesItsExactBlockCount()
    {
        var scene = SceneFile.Parse(BuildGeneration3(
            new SyntheticRecord("CSUM", 2, 6 + (2 * BlockSize)),
            new SyntheticRecord("KLAW", 0, 6)), "music.sb4");

        Assert.True(scene.IsComplete);
        var music = Assert.Single(scene.Records, static record => record.Code == "MUSC");
        Assert.Equal(2, music.Version);
        Assert.Equal(6 + (2 * BlockSize), music.Length);
        Assert.Equal(0, music.ExtraBlocks);
        Assert.Null(SceneRecordTable.Default.SizeOf("MUSC", 2));
    }

    [Theory]
    [InlineData(2, 12)]
    [InlineData(3, 16)]
    public void ModelFieldStatesItsExactBlockCount(ushort version, int fixedPart)
    {
        var data = BuildGeneration3(
            new SyntheticRecord("LDOM", version, fixedPart + BlockSize),
            new SyntheticRecord("KLAW", 0, 6));
        BinaryPrimitives.WriteUInt16LittleEndian(
            data.AsSpan(PreambleLength + CameraLength + 10), 1);

        var scene = SceneFile.Parse(data, "model.sb4");

        Assert.True(scene.IsComplete);
        var model = Assert.Single(scene.Records, static record => record.Code == "MODL");
        Assert.Equal(fixedPart + BlockSize, model.Length);
        Assert.Equal(0, model.ExtraBlocks);
    }

    [Theory]
    [InlineData(2, 12)]
    [InlineData(3, 16)]
    public void ModelCannotGrowPastItsDeclaredBlockCount(ushort version, int fixedPart)
    {
        var scene = SceneFile.Parse(BuildGeneration3(
            new SyntheticRecord("LDOM", version, fixedPart + BlockSize),
            new SyntheticRecord("KLAW", 0, 6)), "model-overrun.sb4");

        Assert.False(scene.IsComplete);
        var model = Assert.Single(scene.Records, static record => record.Code == "MODL");
        Assert.Equal(fixedPart, model.Length);
        Assert.Equal(0, model.ExtraBlocks);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(0, 2)]
    [InlineData(2, 3)]
    public void SpotVersion40UsesBothDynamicListCounts(ushort first, ushort second)
    {
        var data = BuildSpotVersion40(first, second);
        var scene = SceneFile.Parse(data, "spot.sb4");

        Assert.True(scene.IsComplete);
        var spot = Assert.Single(scene.OfCode("SPOT"));
        Assert.Equal(SpotFixedLength + ((first + second) * BlockSize), spot.Length);
        Assert.Equal(0, spot.ExtraBlocks);
    }

    [Fact]
    public void SpotSecondCountFollowsTheFirstListRatherThanItsBaseSlot()
    {
        var data = BuildSpotVersion40(first: 1, second: 2);
        var spotOffset = PreambleLength + CameraLength;

        // This is list-one payload when the first count is nonzero. Reading it as count two would
        // either run out of bounds or manufacture a much larger record.
        BinaryPrimitives.WriteUInt16LittleEndian(
            data.AsSpan(spotOffset + SpotFirstListOffset), ushort.MaxValue);

        var scene = SceneFile.Parse(data, "spot-dynamic-second.sb4");

        Assert.True(scene.IsComplete);
        var spot = Assert.Single(scene.OfCode("SPOT"));
        Assert.Equal(SpotFixedLength + (3 * BlockSize), spot.Length);
        Assert.Equal(0, spot.ExtraBlocks);
    }

    [Theory]
    [InlineData(ushort.MaxValue, 0)]
    [InlineData(0, 1)]
    public void SpotVersion40RejectsOutOfRangeCounts(ushort first, ushort second)
    {
        var data = BuildGeneration3(
            new SyntheticRecord("TOPS", SpotVersion, SpotFixedLength),
            new SyntheticRecord("KLAW", 0, 6));
        var spotOffset = PreambleLength + CameraLength;
        BinaryPrimitives.WriteUInt16LittleEndian(
            data.AsSpan(spotOffset + SpotFirstCountOffset), first);
        if (first == 0)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(
                data.AsSpan(spotOffset + SpotFirstListOffset), second);
        }

        Assert.Null(SceneFile.BaseLength(data, spotOffset));
        Assert.False(SceneFile.Parse(data, "spot-invalid.sb4").IsComplete);
    }

    [Fact]
    public void SpotVersion40CannotGrowPastItsDeclaredLists()
    {
        var data = BuildSpotVersion40(first: 0, second: 0, undeclaredBlocks: 1);
        var scene = SceneFile.Parse(data, "spot-overrun.sb4");

        Assert.False(scene.IsComplete);
        var spot = Assert.Single(scene.OfCode("SPOT"));
        Assert.Equal(SpotFixedLength, spot.Length);
        Assert.Equal(0, spot.ExtraBlocks);
    }

    [Theory]
    [InlineData("NAD2", "2DAN", 40, CompactFirstCountOffset, CompactFirstListOffset, CompactFixedLength)]
    [InlineData("BOD2", "2DOB", 40, CompactFirstCountOffset, CompactFirstListOffset, CompactFixedLength)]
    [InlineData("IVOM", "MOVI", 40, CompactFirstCountOffset, CompactFirstListOffset, CompactFixedLength)]
    [InlineData("KNIB", "BINK", 40, CompactFirstCountOffset, CompactFirstListOffset, CompactFixedLength)]
    [InlineData("XCPN", "NPCX", 43, ExtendedFirstCountOffset, ExtendedFirstListOffset, ExtendedFixedLength)]
    [InlineData("METI", "ITEM", 43, ExtendedFirstCountOffset, ExtendedFirstListOffset, ExtendedFixedLength)]
    [InlineData("XXCP", "PCXX", 43, ExtendedFirstCountOffset, ExtendedFirstListOffset, ExtendedFixedLength)]
    [InlineData("IVNI", "INVI", 43, ExtendedFirstCountOffset, ExtendedFirstListOffset, ExtendedFixedLength)]
    [InlineData("ROOD", "DOOR", 43, ExtendedFirstCountOffset, ExtendedFirstListOffset, ExtendedFixedLength)]
    public void OtherDynamicRootsUseBothDynamicListCounts(
        string diskTag,
        string code,
        ushort version,
        int firstCountOffset,
        int firstListOffset,
        int fixedLength)
    {
        var data = BuildDynamicRoot(
            diskTag,
            version,
            firstCountOffset,
            firstListOffset,
            fixedLength,
            first: 2,
            second: 3);

        var scene = SceneFile.Parse(data, $"{code}.sb4");

        Assert.True(scene.IsComplete);
        var record = Assert.Single(scene.OfCode(code));
        Assert.Equal(fixedLength + (5 * BlockSize), record.Length);
        Assert.Equal(0, record.ExtraBlocks);
    }

    [Theory]
    [InlineData("NAD2", 40, CompactFirstCountOffset, CompactFirstListOffset, CompactFixedLength)]
    [InlineData("BOD2", 40, CompactFirstCountOffset, CompactFirstListOffset, CompactFixedLength)]
    [InlineData("IVOM", 40, CompactFirstCountOffset, CompactFirstListOffset, CompactFixedLength)]
    [InlineData("KNIB", 40, CompactFirstCountOffset, CompactFirstListOffset, CompactFixedLength)]
    [InlineData("XCPN", 43, ExtendedFirstCountOffset, ExtendedFirstListOffset, ExtendedFixedLength)]
    [InlineData("METI", 43, ExtendedFirstCountOffset, ExtendedFirstListOffset, ExtendedFixedLength)]
    [InlineData("XXCP", 43, ExtendedFirstCountOffset, ExtendedFirstListOffset, ExtendedFixedLength)]
    [InlineData("IVNI", 43, ExtendedFirstCountOffset, ExtendedFirstListOffset, ExtendedFixedLength)]
    [InlineData("ROOD", 43, ExtendedFirstCountOffset, ExtendedFirstListOffset, ExtendedFixedLength)]
    public void DynamicRootsCannotGrowPastTheirDeclaredLists(
        string diskTag,
        ushort version,
        int firstCountOffset,
        int firstListOffset,
        int fixedLength)
    {
        var data = BuildDynamicRoot(
            diskTag,
            version,
            firstCountOffset,
            firstListOffset,
            fixedLength,
            first: 0,
            second: 0,
            undeclaredBlocks: 1);

        var scene = SceneFile.Parse(data, "dynamic-overrun.sb4");

        Assert.False(scene.IsComplete);
        Assert.Equal(fixedLength, scene.Records[1].Length);
        Assert.Equal(0, scene.Records[1].ExtraBlocks);
    }

    [Theory]
    [InlineData("XCPN")]
    [InlineData("METI")]
    [InlineData("XXCP")]
    [InlineData("IVNI")]
    [InlineData("ROOD")]
    public void ExtendedDynamicRootsRejectOutOfRangeCounts(string diskTag)
    {
        var data = BuildGeneration3(
            new SyntheticRecord(diskTag, ExtendedRootVersion, ExtendedFixedLength),
            new SyntheticRecord("KLAW", 0, 6));
        var recordOffset = PreambleLength + CameraLength;
        BinaryPrimitives.WriteUInt16LittleEndian(
            data.AsSpan(recordOffset + ExtendedFirstCountOffset), ushort.MaxValue);

        Assert.Null(SceneFile.BaseLength(data, recordOffset));
        Assert.False(SceneFile.Parse(data, "dynamic-invalid.sb4").IsComplete);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 2)]
    [InlineData(1, 1)]
    public void MovieIdleUsesItsDeclaredBlockCount(ushort version, ushort blocks)
    {
        var length = IdleFixedLength + (blocks * BlockSize);
        var data = BuildGeneration3(
            new SyntheticRecord("ELDI", version, length),
            new SyntheticRecord("KLAW", 0, 6));
        var recordOffset = PreambleLength + CameraLength;
        BinaryPrimitives.WriteUInt16LittleEndian(
            data.AsSpan(recordOffset + IdleBlockCountOffset), blocks);

        var scene = SceneFile.Parse(data, "idle.sb4");

        Assert.True(scene.IsComplete);
        var idle = Assert.Single(scene.OfCode("IDLE"));
        Assert.Equal(length, idle.Length);
        Assert.Equal(0, idle.ExtraBlocks);
    }

    [Fact]
    public void MovieIdleCannotGrowPastItsDeclaredBlockCount()
    {
        var data = BuildGeneration3(
            new SyntheticRecord("ELDI", 0, IdleFixedLength + BlockSize),
            new SyntheticRecord("KLAW", 0, 6));

        var scene = SceneFile.Parse(data, "idle-overrun.sb4");

        Assert.False(scene.IsComplete);
        var idle = Assert.Single(scene.OfCode("IDLE"));
        Assert.Equal(IdleFixedLength, idle.Length);
        Assert.Equal(0, idle.ExtraBlocks);
    }

    [Fact]
    public void LcpIdleBytesDoNotAcquireTheMovieExactRule()
    {
        var data = BuildGeneration3WithSelfPath(
            "Scenes\\Synthetic.sb5",
            new SyntheticRecord("ELDI", 0, IdleFixedLength + BlockSize),
            new SyntheticRecord("KLAW", 0, 6));

        var scene = SceneFile.Parse(data, "idle.sb5");

        Assert.True(scene.IsComplete);
        var idle = Assert.Single(scene.OfCode("IDLE"));
        Assert.Equal(IdleFixedLength + BlockSize, idle.Length);
        Assert.Equal(1, idle.ExtraBlocks);
    }

    [Fact]
    public void MovieIdleRejectsAnOutOfRangeBlockCount()
    {
        var data = BuildGeneration3(
            new SyntheticRecord("ELDI", 0, IdleFixedLength),
            new SyntheticRecord("KLAW", 0, 6));
        var recordOffset = PreambleLength + CameraLength;
        BinaryPrimitives.WriteUInt16LittleEndian(
            data.AsSpan(recordOffset + IdleBlockCountOffset), ushort.MaxValue);

        Assert.Null(SceneFile.BaseLength(data, recordOffset));
        Assert.False(SceneFile.Parse(data, "idle-invalid.sb4").IsComplete);
    }

    [Fact]
    public void NegativeDynamicCountsAreRejectedEvenWhenTheirUnsignedLengthsFit()
    {
        var unsignedLength = CompactFixedLength + (ushort.MaxValue * BlockSize);
        var data = new byte[PreambleLength + unsignedLength];

        WriteTag(data, 0, "TOPS");
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(4), SpotVersion);
        BinaryPrimitives.WriteUInt16LittleEndian(
            data.AsSpan(CompactFirstCountOffset), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(
            data.AsSpan(CompactFirstListOffset), ushort.MaxValue);
        Assert.Null(SceneFile.BaseLength(data, 0));

        BinaryPrimitives.WriteUInt16LittleEndian(
            data.AsSpan(CompactFirstCountOffset), ushort.MaxValue);
        BinaryPrimitives.WriteUInt16LittleEndian(
            data.AsSpan(CompactFirstListOffset + (ushort.MaxValue * BlockSize)), 0);
        Assert.Null(SceneFile.BaseLength(data, 0));

        WriteTag(data, 0, "NECS");
        Encoding.ASCII.GetBytes("Scenes\\Synthetic.sb4", data.AsSpan(4));
        WriteTag(data, PreambleLength, "ELDI");
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(PreambleLength + 4), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(
            data.AsSpan(PreambleLength + IdleBlockCountOffset), ushort.MaxValue);
        Assert.Null(SceneFile.BaseLength(data, PreambleLength));
    }

    [Theory]
    [InlineData(39, true)]
    [InlineData(40, false)]
    public void BlockResolverTriesCountsZeroThroughThirtyNine(int blocks, bool expectedComplete)
    {
        var scene = SceneFile.Parse(BuildGeneration3(
            new SyntheticRecord("TOPS", 14, 188 + (blocks * BlockSize)),
            new SyntheticRecord("KLAW", 0, 6)), "blocks.sb4");

        Assert.Equal(expectedComplete, scene.IsComplete);
        var spot = Assert.Single(scene.Records, static record => record.Code == "SPOT");
        Assert.Equal(expectedComplete ? blocks : 0, spot.ExtraBlocks);
    }

    [Theory]
    [InlineData("2DOB", 31, 1134)]
    [InlineData("2DOB", 39, 1416)]
    [InlineData("BINK", 1, 86)]
    [InlineData("EVNT", 1, 518)]
    [InlineData("EVNT", 2, 1030)]
    [InlineData("SPRT", 2, 12)]
    public void RegeneratedRecordSizesArePinned(string code, int version, int size) =>
        Assert.Equal(size, SceneRecordTable.Default.SizeOf(code, version));

    private static byte[] BuildGeneration3(params SyntheticRecord[] tail)
        => BuildGeneration3WithSelfPath("Scenes\\Synthetic.sb4", tail);

    private static byte[] BuildGeneration3WithSelfPath(
        string selfPath,
        params SyntheticRecord[] tail)
    {
        var length = PreambleLength + CameraLength + tail.Sum(static record => record.Length) + 4;
        var data = new byte[length];

        WriteTag(data, 0, "NECS");
        Encoding.ASCII.GetBytes(selfPath, data.AsSpan(4));

        var offset = PreambleLength;
        WriteTag(data, offset, "RMAC");
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(offset + 4), 20);
        offset += CameraLength;

        foreach (var record in tail)
        {
            Assert.True(record.Length >= 6);
            WriteTag(data, offset, record.DiskTag);
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(offset + 4), record.Word);
            offset += record.Length;
        }

        WriteTag(data, offset, "ENOD");
        return data;
    }

    private static byte[] BuildSpotVersion40(
        ushort first, ushort second, int undeclaredBlocks = 0)
        => BuildDynamicRoot(
            "TOPS",
            SpotVersion,
            CompactFirstCountOffset,
            CompactFirstListOffset,
            CompactFixedLength,
            first,
            second,
            undeclaredBlocks);

    private static byte[] BuildDynamicRoot(
        string diskTag,
        ushort version,
        int firstCountOffset,
        int firstListOffset,
        int fixedLength,
        ushort first,
        ushort second,
        int undeclaredBlocks = 0)
    {
        var declaredLength = fixedLength + ((first + second) * BlockSize);
        var data = BuildGeneration3(
            new SyntheticRecord(
                diskTag,
                version,
                declaredLength + (undeclaredBlocks * BlockSize)),
            new SyntheticRecord("KLAW", 0, 6));
        var recordOffset = PreambleLength + CameraLength;
        BinaryPrimitives.WriteUInt16LittleEndian(
            data.AsSpan(recordOffset + firstCountOffset), first);
        var secondCountOffset = recordOffset + firstListOffset + (first * BlockSize);
        BinaryPrimitives.WriteUInt16LittleEndian(
            data.AsSpan(secondCountOffset), second);
        return data;
    }

    private static void WriteTag(Span<byte> destination, int offset, string tag) =>
        Encoding.ASCII.GetBytes(tag, destination[offset..(offset + 4)]);

    private readonly record struct SyntheticRecord(string DiskTag, ushort Word, int Length);

    private const int PreambleLength = 4 + 256;
    private const int CameraLength = 4170;
    private const int BlockSize = 512;
    private const ushort SpotVersion = 40;
    private const ushort ExtendedRootVersion = 43;
    private const int CompactFirstCountOffset = 866;
    private const int CompactFirstListOffset = 868;
    private const int CompactFixedLength = 1420;
    private const int ExtendedFirstCountOffset = 878;
    private const int ExtendedFirstListOffset = 880;
    private const int ExtendedFixedLength = 1432;
    private const int IdleBlockCountOffset = 8;
    private const int IdleFixedLength = 10;

    private const int SpotFirstCountOffset = CompactFirstCountOffset;
    private const int SpotFirstListOffset = CompactFirstListOffset;
    private const int SpotFixedLength = CompactFixedLength;
}
