using System.Buffers.Binary;
using System.Text;
using AweMultitool.Core.Formats.Scene;

namespace AweMultitool.Tests.Core.Formats.Scene;

public sealed class SceneFileTests
{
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
    private const int LcpIdleFixedLength = 34;
    private const int AnimationFixedLength = 32;
    private const int AnimationFieldLength = 384;
    private const int WalkFixedLength = 6;
    private const int WalkEntryLength = 26;
    private const int ItemTrailerLength = 24;

    private const int SpotFirstCountOffset = CompactFirstCountOffset;
    private const int SpotFirstListOffset = CompactFirstListOffset;
    private const int SpotFixedLength = CompactFixedLength;

    [Fact]
    public void Generation3DoneSentinelIsConsumedButIsNotARecord()
    {
        var scene = SceneFile.Parse(BuildGeneration3(), "empty.sb4", TestContext.Current.CancellationToken);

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

        var scene = SceneFile.Parse(data, "truncated.sb4", TestContext.Current.CancellationToken);

        Assert.False(scene.HasTerminator);
        Assert.False(scene.IsComplete);
        Assert.Equal(scene.Length, scene.BytesConsumed);
    }

    [Fact]
    public void MusicWordStatesItsExactBlockCount()
    {
        var scene = SceneFile.Parse(BuildGeneration3(
            new SyntheticRecord("CSUM", 2, 6 + 2 * BlockSize),
            new SyntheticRecord("KLAW", 0, 6)), "music.sb4", TestContext.Current.CancellationToken);

        Assert.True(scene.IsComplete);
        var music = Assert.Single(scene.Records, static record => record.Code == "MUSC");
        Assert.Equal(2, music.Version);
        Assert.Equal(6 + 2 * BlockSize, music.Length);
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

        var scene = SceneFile.Parse(data, "model.sb4", TestContext.Current.CancellationToken);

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
            new SyntheticRecord("KLAW", 0, 6)), "model-overrun.sb4", TestContext.Current.CancellationToken);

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
        var scene = SceneFile.Parse(data, "spot.sb4", TestContext.Current.CancellationToken);

        Assert.True(scene.IsComplete);
        var spot = Assert.Single(scene.OfCode("SPOT"));
        Assert.Equal(SpotFixedLength + (first + second) * BlockSize, spot.Length);
        Assert.Equal(0, spot.ExtraBlocks);
    }

    [Fact]
    public void SpotSecondCountFollowsTheFirstListRatherThanItsBaseSlot()
    {
        var data = BuildSpotVersion40(1, 2);
        var spotOffset = PreambleLength + CameraLength;

        // This is list-one payload when the first count is nonzero. Reading it as count two would
        // either run out of bounds or manufacture a much larger record.
        BinaryPrimitives.WriteUInt16LittleEndian(
            data.AsSpan(spotOffset + SpotFirstListOffset), ushort.MaxValue);

        var scene = SceneFile.Parse(data, "spot-dynamic-second.sb4", TestContext.Current.CancellationToken);

        Assert.True(scene.IsComplete);
        var spot = Assert.Single(scene.OfCode("SPOT"));
        Assert.Equal(SpotFixedLength + 3 * BlockSize, spot.Length);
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
        Assert.False(SceneFile.Parse(data, "spot-invalid.sb4", TestContext.Current.CancellationToken).IsComplete);
    }

    [Fact]
    public void SpotVersion40CannotGrowPastItsDeclaredLists()
    {
        var data = BuildSpotVersion40(0, 0, 1);
        var scene = SceneFile.Parse(data, "spot-overrun.sb4", TestContext.Current.CancellationToken);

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
            2,
            3);

        var scene = SceneFile.Parse(data, $"{code}.sb4", TestContext.Current.CancellationToken);

        Assert.True(scene.IsComplete);
        var record = Assert.Single(scene.OfCode(code));
        Assert.Equal(fixedLength + 5 * BlockSize, record.Length);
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
            0,
            0,
            1);

        var scene = SceneFile.Parse(data, "dynamic-overrun.sb4", TestContext.Current.CancellationToken);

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
        Assert.False(SceneFile.Parse(data, "dynamic-invalid.sb4", TestContext.Current.CancellationToken).IsComplete);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 2)]
    [InlineData(1, 1)]
    public void MovieIdleUsesItsDeclaredBlockCount(ushort version, ushort blocks)
    {
        var length = IdleFixedLength + blocks * BlockSize;
        var data = BuildGeneration3(
            new SyntheticRecord("ELDI", version, length),
            new SyntheticRecord("KLAW", 0, 6));
        var recordOffset = PreambleLength + CameraLength;
        BinaryPrimitives.WriteUInt16LittleEndian(
            data.AsSpan(recordOffset + IdleBlockCountOffset), blocks);

        var scene = SceneFile.Parse(data, "idle.sb4", TestContext.Current.CancellationToken);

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

        var scene = SceneFile.Parse(data, "idle-overrun.sb4", TestContext.Current.CancellationToken);

        Assert.False(scene.IsComplete);
        var idle = Assert.Single(scene.OfCode("IDLE"));
        Assert.Equal(IdleFixedLength, idle.Length);
        Assert.Equal(0, idle.ExtraBlocks);
    }

    [Fact]
    public void LcpNpcChainUsesItsLongerIdleLayout()
    {
        var data = BuildGeneration3WithSelfPath(
            "Scenes\\Synthetic.sb5",
            new SyntheticRecord("XCPN", ExtendedRootVersion, ExtendedFixedLength),
            new SyntheticRecord("LDOM", 3, 16),
            new SyntheticRecord("MINA", 8, AnimationFixedLength),
            new SyntheticRecord("KLAW", 0, WalkFixedLength),
            new SyntheticRecord("ELDI", 0, LcpIdleFixedLength));

        var scene = SceneFile.Parse(data, "idle.sb5", TestContext.Current.CancellationToken);

        Assert.True(scene.IsComplete);
        var idle = Assert.Single(scene.OfCode("IDLE"));
        Assert.Equal(LcpIdleFixedLength, idle.Length);
        Assert.Equal(0, idle.ExtraBlocks);
    }

    [Theory]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(13)]
    [InlineData(17)]
    public void Generation3AnimationFieldCountStatesItsExactLength(ushort fields)
    {
        var length = AnimationFixedLength + (fields - 8) * AnimationFieldLength;
        var scene = SceneFile.Parse(BuildGeneration3(
            new SyntheticRecord("MINA", fields, length),
            new SyntheticRecord("KLAW", 0, WalkFixedLength)), "animation.sb4", TestContext.Current.CancellationToken);

        Assert.True(scene.IsComplete);
        var animation = Assert.Single(scene.OfCode("ANIM"));
        Assert.Equal(length, animation.Length);
        Assert.Equal(0, animation.ExtraBlocks);
    }

    [Fact]
    public void Generation3AnimationRejectsAFieldCountBelowTheWriterDomain()
    {
        var data = BuildGeneration3(new SyntheticRecord("MINA", 7, AnimationFixedLength));
        var recordOffset = PreambleLength + CameraLength;

        Assert.Null(SceneFile.BaseLength(data, recordOffset));
        Assert.False(SceneFile.Parse(data, "animation-v7.sb4", TestContext.Current.CancellationToken).IsComplete);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(7)]
    public void Generation3WalkCountStatesItsExactLength(ushort entries)
    {
        var length = WalkFixedLength + entries * WalkEntryLength;
        var scene = SceneFile.Parse(BuildGeneration3(
            new SyntheticRecord("KLAW", entries, length)), "walk.sb4", TestContext.Current.CancellationToken);

        Assert.True(scene.IsComplete);
        var walk = Assert.Single(scene.OfCode("WALK"));
        Assert.Equal(length, walk.Length);
        Assert.Equal(0, walk.ExtraBlocks);
    }

    [Theory]
    [InlineData("Scenes\\Synthetic.sb4", 1)]
    [InlineData("Scenes\\Synthetic.sb5", 3)]
    public void Generation3EventCountStatesItsExactLength(string selfPath, ushort entries)
    {
        var length = WalkFixedLength + entries * BlockSize;
        var scene = SceneFile.Parse(BuildGeneration3WithSelfPath(
            selfPath,
            new SyntheticRecord("TNVE", entries, length)), "event.scene", TestContext.Current.CancellationToken);

        Assert.True(scene.IsComplete);
        var eventRecord = Assert.Single(scene.OfCode("EVNT"));
        Assert.Equal(length, eventRecord.Length);
        Assert.Equal(0, eventRecord.ExtraBlocks);
    }

    [Theory]
    [InlineData("MINA", 8, AnimationFixedLength, "ANIM")]
    [InlineData("KLAW", 0, WalkFixedLength, "WALK")]
    [InlineData("TNVE", 0, WalkFixedLength, "EVNT")]
    public void Generation3FieldBackedChunksCannotGrowPastTheirDeclaredCounts(
        string diskTag,
        ushort word,
        int declaredLength,
        string code)
    {
        var scene = SceneFile.Parse(BuildGeneration3(
                new SyntheticRecord(diskTag, word, declaredLength + BlockSize)),
            $"{code}-overrun.sb4", TestContext.Current.CancellationToken);

        Assert.False(scene.IsComplete);
        var record = Assert.Single(scene.OfCode(code));
        Assert.Equal(declaredLength, record.Length);
        Assert.Equal(0, record.ExtraBlocks);
    }

    [Fact]
    public void LcpIdleCannotGrowPastItsDeclaredCount()
    {
        var scene = SceneFile.Parse(BuildGeneration3WithSelfPath(
                "Scenes\\Synthetic.sb5",
                new SyntheticRecord("XCPN", ExtendedRootVersion, ExtendedFixedLength),
                new SyntheticRecord("LDOM", 3, 16),
                new SyntheticRecord("MINA", 8, AnimationFixedLength),
                new SyntheticRecord("KLAW", 0, WalkFixedLength),
                new SyntheticRecord("ELDI", 0, LcpIdleFixedLength + BlockSize)),
            "idle-overrun.sb5", TestContext.Current.CancellationToken);

        Assert.False(scene.IsComplete);
        var idle = Assert.Single(scene.OfCode("IDLE"));
        Assert.Equal(LcpIdleFixedLength, idle.Length);
        Assert.Equal(0, idle.ExtraBlocks);
    }

    [Theory]
    [InlineData("METI", "ITEM")]
    [InlineData("IVNI", "INVI")]
    public void LcpItemChainConsumesItsUntaggedOwnerTrailer(string diskTag, string code)
    {
        var data = BuildGeneration3WithSelfPath(
            "Scenes\\Synthetic.sb5",
            new SyntheticRecord(diskTag, ExtendedRootVersion, ExtendedFixedLength),
            new SyntheticRecord("LDOM", 3, 16),
            new SyntheticRecord("MINA", 8, AnimationFixedLength, ItemTrailerLength),
            new SyntheticRecord("TNVE", 0, WalkFixedLength));

        var scene = SceneFile.Parse(data, "item.sb5", TestContext.Current.CancellationToken);

        Assert.True(scene.IsComplete);
        Assert.Equal(["CAMR", code, "MODL", "ANIM", "EVNT"],
            scene.Records.Select(static record => record.Code));
        var animation = Assert.Single(scene.OfCode("ANIM"));
        Assert.Equal(AnimationFixedLength, animation.Length);
        Assert.Equal(ItemTrailerLength, animation.TrailingLength);
        Assert.Equal(AnimationFixedLength, animation.Data.Length);
    }

    [Fact]
    public void LcpItemTrailerCannotMasqueradeAsARecord()
    {
        var data = BuildGeneration3WithSelfPath(
            "Scenes\\Synthetic.sb5",
            new SyntheticRecord("METI", ExtendedRootVersion, ExtendedFixedLength),
            new SyntheticRecord("LDOM", 3, 16),
            new SyntheticRecord("MINA", 8, AnimationFixedLength, ItemTrailerLength),
            new SyntheticRecord("TNVE", 0, WalkFixedLength));
        var trailerOffset = PreambleLength + CameraLength + ExtendedFixedLength + 16 +
                            AnimationFixedLength;
        WriteTag(data, trailerOffset, "BOD2");
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(trailerOffset + 4), 40);

        var scene = SceneFile.Parse(data, "deceptive-item.sb5", TestContext.Current.CancellationToken);

        Assert.True(scene.IsComplete);
        Assert.Empty(scene.OfCode("2DOB"));
        Assert.Equal(["CAMR", "ITEM", "MODL", "ANIM", "EVNT"],
            scene.Records.Select(static record => record.Code));
        var animation = Assert.Single(scene.OfCode("ANIM"));
        Assert.True(animation.TrailingData.Span[..4].SequenceEqual("BOD2"u8));
    }

    [Fact]
    public void LcpPlayerAndDoorChainsStopAtTheirDeclaredDerivedType()
    {
        var scene = SceneFile.Parse(BuildGeneration3WithSelfPath(
            "Scenes\\Synthetic.sb5",
            new SyntheticRecord("XXCP", ExtendedRootVersion, ExtendedFixedLength),
            new SyntheticRecord("LDOM", 3, 16),
            new SyntheticRecord("MINA", 8, AnimationFixedLength),
            new SyntheticRecord("KLAW", 2, WalkFixedLength + 2 * WalkEntryLength),
            new SyntheticRecord("ROOD", ExtendedRootVersion, ExtendedFixedLength),
            new SyntheticRecord("LDOM", 3, 16),
            new SyntheticRecord("MINA", 8, AnimationFixedLength)), "derived.sb5", TestContext.Current.CancellationToken);

        Assert.True(scene.IsComplete);
        Assert.Equal(
            ["CAMR", "PCXX", "MODL", "ANIM", "WALK", "DOOR", "MODL", "ANIM"],
            scene.Records.Select(static record => record.Code));
    }

    [Fact]
    public void LcpDerivedChunksRequireTheirOwnersAndExactOrder()
    {
        var orphan = SceneFile.Parse(BuildGeneration3WithSelfPath(
            "Scenes\\Synthetic.sb5",
            new SyntheticRecord("MINA", 8, AnimationFixedLength)), "orphan.sb5", TestContext.Current.CancellationToken);
        var wrongOrder = SceneFile.Parse(BuildGeneration3WithSelfPath(
            "Scenes\\Synthetic.sb5",
            new SyntheticRecord("XCPN", ExtendedRootVersion, ExtendedFixedLength),
            new SyntheticRecord("MINA", 8, AnimationFixedLength)), "wrong-order.sb5", TestContext.Current.CancellationToken);

        Assert.False(orphan.IsComplete);
        Assert.DoesNotContain(orphan.Records, static record => record.Code == "ANIM");
        Assert.False(wrongOrder.IsComplete);
        Assert.Equal(["CAMR", "NPCX"], wrongOrder.Records.Select(static record => record.Code));
    }

    [Fact]
    public void LcpPartialOwnerChainAtDoneIsPreservedButIncomplete()
    {
        var scene = SceneFile.Parse(BuildGeneration3WithSelfPath(
                "Scenes\\Synthetic.sb5",
                new SyntheticRecord("XCPN", ExtendedRootVersion, ExtendedFixedLength),
                new SyntheticRecord("LDOM", 3, 16),
                new SyntheticRecord("MINA", 8, AnimationFixedLength)),
            "missing-chain.sb5", TestContext.Current.CancellationToken);

        Assert.False(scene.IsComplete);
        Assert.Equal(scene.Length - 4, scene.BytesConsumed);
        Assert.Equal(
            ["CAMR", "NPCX", "MODL", "ANIM"],
            scene.Records.Select(static record => record.Code));
    }

    [Fact]
    public void CameraCannotGrowToAbsorbAMalformedOwnerChain()
    {
        // NPCX plus 104 stray bytes is exactly three 512-byte blocks. Before CAMR was marked exact,
        // fallback could enlarge the camera by those three blocks and manufacture clean closure.
        var scene = SceneFile.Parse(BuildGeneration3WithSelfPath(
            "Scenes\\Synthetic.sb5",
            new SyntheticRecord(
                "XCPN",
                ExtendedRootVersion,
                ExtendedFixedLength + 104)), "camera-overrun.sb5", TestContext.Current.CancellationToken);

        Assert.False(scene.IsComplete);
        var camera = Assert.Single(scene.OfCode("CAMR"));
        Assert.Equal(CameraLength, camera.Length);
        Assert.Equal(0, camera.ExtraBlocks);
    }

    [Fact]
    public void LcpOwnerChainRejectsVersionsItsWriterDoesNotEmit()
    {
        var badModel = SceneFile.Parse(BuildGeneration3WithSelfPath(
            "Scenes\\Synthetic.sb5",
            new SyntheticRecord("XCPN", ExtendedRootVersion, ExtendedFixedLength),
            new SyntheticRecord("LDOM", 2, 12)), "model-v2.sb5", TestContext.Current.CancellationToken);
        var badAnimation = SceneFile.Parse(BuildGeneration3WithSelfPath(
            "Scenes\\Synthetic.sb5",
            new SyntheticRecord("XCPN", ExtendedRootVersion, ExtendedFixedLength),
            new SyntheticRecord("LDOM", 3, 16),
            new SyntheticRecord("MINA", 7, AnimationFixedLength)), "animation-v7.sb5", TestContext.Current.CancellationToken);
        var badIdle = SceneFile.Parse(BuildGeneration3WithSelfPath(
            "Scenes\\Synthetic.sb5",
            new SyntheticRecord("XCPN", ExtendedRootVersion, ExtendedFixedLength),
            new SyntheticRecord("LDOM", 3, 16),
            new SyntheticRecord("MINA", 8, AnimationFixedLength),
            new SyntheticRecord("KLAW", 0, WalkFixedLength),
            new SyntheticRecord("ELDI", 1, LcpIdleFixedLength)), "idle-v1.sb5", TestContext.Current.CancellationToken);

        Assert.False(badModel.IsComplete);
        Assert.False(badAnimation.IsComplete);
        Assert.False(badIdle.IsComplete);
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
        Assert.False(SceneFile.Parse(data, "idle-invalid.sb4", TestContext.Current.CancellationToken).IsComplete);
    }

    [Fact]
    public void NegativeDynamicCountsAreRejectedEvenWhenTheirUnsignedLengthsFit()
    {
        var unsignedLength = CompactFixedLength + ushort.MaxValue * BlockSize;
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
            data.AsSpan(CompactFirstListOffset + ushort.MaxValue * BlockSize), 0);
        Assert.Null(SceneFile.BaseLength(data, 0));

        WriteTag(data, 0, "NECS");
        Encoding.ASCII.GetBytes("Scenes\\Synthetic.sb4", data.AsSpan(4));
        WriteTag(data, PreambleLength, "ELDI");
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(PreambleLength + 4), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(
            data.AsSpan(PreambleLength + IdleBlockCountOffset), ushort.MaxValue);
        Assert.Null(SceneFile.BaseLength(data, PreambleLength));

        WriteTag(data, PreambleLength, "MINA");
        BinaryPrimitives.WriteUInt16LittleEndian(
            data.AsSpan(PreambleLength + 4), ushort.MaxValue);
        Assert.Null(SceneFile.BaseLength(data, PreambleLength));

        WriteTag(data, PreambleLength, "KLAW");
        Assert.Null(SceneFile.BaseLength(data, PreambleLength));

        WriteTag(data, PreambleLength, "TNVE");
        Assert.Null(SceneFile.BaseLength(data, PreambleLength));

        Encoding.ASCII.GetBytes("Scenes\\Synthetic.sb5", data.AsSpan(4));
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
            new SyntheticRecord("TOPS", 14, 188 + blocks * BlockSize),
            new SyntheticRecord("KLAW", 0, 6)), "blocks.sb4", TestContext.Current.CancellationToken);

        Assert.Equal(expectedComplete, scene.IsComplete);
        var spot = Assert.Single(scene.Records, static record => record.Code == "SPOT");
        Assert.Equal(expectedComplete ? blocks : 0, spot.ExtraBlocks);
    }

    [Theory]
    [InlineData("2DOB", 31, 1134)]
    [InlineData("2DOB", 39, 1416)]
    [InlineData("BINK", 1, 86)]
    [InlineData("SPRT", 2, 12)]
    public void RegeneratedRecordSizesArePinned(string code, int version, int size)
    {
        Assert.Equal(size, SceneRecordTable.Default.SizeOf(code, version));
    }

    [Theory]
    [InlineData("ANIM", 8)]
    [InlineData("ANIM", 17)]
    [InlineData("WALK", 0)]
    [InlineData("WALK", 6)]
    [InlineData("EVNT", 1)]
    [InlineData("EVNT", 2)]
    [InlineData("IDLE", 0)]
    [InlineData("2DOB", 40)]
    [InlineData("2DAN", 40)]
    [InlineData("MOVI", 40)]
    [InlineData("BINK", 40)]
    [InlineData("SPOT", 40)]
    [InlineData("NPCX", 43)]
    [InlineData("ITEM", 43)]
    [InlineData("INVI", 43)]
    [InlineData("PCXX", 43)]
    [InlineData("DOOR", 43)]
    public void FieldBackedGeneration3ShapesStayOutOfTheRecordTable(string code, int version)
    {
        Assert.Equal(63, SceneRecordTable.Default.Count);
        Assert.Equal(1, SceneRecordTable.Default.FallbackCount);
        Assert.Null(SceneRecordTable.Default.SizeOf(code, version));
        Assert.Equal(164, SceneRecordTable.Default.SizeOf("STPT", 39062));
        Assert.Null(SceneRecordTable.Default.SizeOf("PIEC", ushort.MaxValue));
    }

    private static byte[] BuildGeneration3(params SyntheticRecord[] tail)
    {
        return BuildGeneration3WithSelfPath("Scenes\\Synthetic.sb4", tail);
    }

    private static byte[] BuildGeneration3WithSelfPath(
        string selfPath,
        params SyntheticRecord[] tail)
    {
        var length = PreambleLength + CameraLength +
                     tail.Sum(static record => record.Length + record.TrailingLength) + 4;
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
            offset += record.Length + record.TrailingLength;
        }

        WriteTag(data, offset, "ENOD");
        return data;
    }

    private static byte[] BuildSpotVersion40(
        ushort first, ushort second, int undeclaredBlocks = 0)
    {
        return BuildDynamicRoot(
            "TOPS",
            SpotVersion,
            CompactFirstCountOffset,
            CompactFirstListOffset,
            CompactFixedLength,
            first,
            second,
            undeclaredBlocks);
    }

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
        var declaredLength = fixedLength + (first + second) * BlockSize;
        var data = BuildGeneration3(
            new SyntheticRecord(
                diskTag,
                version,
                declaredLength + undeclaredBlocks * BlockSize),
            new SyntheticRecord("KLAW", 0, 6));
        var recordOffset = PreambleLength + CameraLength;
        BinaryPrimitives.WriteUInt16LittleEndian(
            data.AsSpan(recordOffset + firstCountOffset), first);
        var secondCountOffset = recordOffset + firstListOffset + first * BlockSize;
        BinaryPrimitives.WriteUInt16LittleEndian(
            data.AsSpan(secondCountOffset), second);
        return data;
    }

    private static void WriteTag(Span<byte> destination, int offset, string tag)
    {
        Encoding.ASCII.GetBytes(tag, destination[offset..(offset + 4)]);
    }

    private readonly record struct SyntheticRecord(
        string DiskTag,
        ushort Word,
        int Length,
        int TrailingLength = 0);
}