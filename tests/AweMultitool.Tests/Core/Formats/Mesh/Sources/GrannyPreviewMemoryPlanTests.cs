// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Formats.Granny;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Formats.Mesh.Sources;

/// <summary>Checks original-header admission without decompressing synthetic compressed payloads.</summary>
public sealed class GrannyPreviewMemoryPlanTests
{
    private const long MiB = 1024L * 1024;

    /// <summary>Small compressed inputs reserve their declared expansion; ordinary inputs retain their complete encoded extent.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EstimateUsesGreaterOfEncodedAndExpandedBytes(bool compressed)
    {
        var bytes = ModelBytes();
        if (compressed) SetExpansion(bytes, 64 * 1024 * 1024);
        await using var source = new BfbbOutfitTestSource();
        var item = new ModelSourceItem(source, source.Add("models/body.gr2", bytes, "original"));
        await using var cache = new AseModelReadCache();
        using var input = new MemoryStream(bytes, writable: false);

        var plan = Assert.IsType<GrannyPreviewMemoryPlan>(await GrannyPreviewMemoryPlan.TryCreateAsync(
            Preview(item, input, cache), TestContext.Current.CancellationToken));

        var expected = compressed ? 64 * MiB : bytes.LongLength;
        Assert.Equal(expected, plan.Estimate.SourceBytes);
        var allowance = 1024 * MiB + (compressed ? 64 * MiB : 8192);
        Assert.Equal(allowance, plan.Estimate.CompanionBytes);
        Assert.Equal(Math.Max(ModelMemoryEstimate.MinimumAvailableBytes,
            8 * expected + allowance + ModelMemoryEstimate.ExecutionReserveBytes), plan.Estimate.RequiredAvailableBytes);
        Assert.Equal(bytes.Length, plan.Require(item).EncodedBytes);
        Assert.Equal(compressed ? 64 * 1024 * 1024 : 8192, plan.Require(item).ExpandedBytes);
        Assert.Equal(0, input.Position);
        Assert.Equal(0x58 + 44, Assert.Single(source.Opened).Stream.Position);
        await cache.DisposeAsync();
        Assert.True(Assert.Single(source.Opened).Stream.Disposed);
        Assert.False(source.Disposed);
        Assert.True(input.CanRead);
    }

    /// <summary>Codec workspace comes from the section descriptor even when the observation reads no codec data.</summary>
    [Theory]
    [InlineData(Gr2Compression.None)]
    [InlineData(Gr2Compression.Oodle0)]
    [InlineData(Gr2Compression.Oodle1)]
    public async Task HeaderIncludesOnlyTheSelectedDecoderWorkspace(Gr2Compression codec)
    {
        var bytes = ModelBytes();
        Write(bytes, 0x58, (uint)codec);
        await using var source = new BfbbOutfitTestSource();
        var item = new ModelSourceItem(source, source.Add("model.gr2", bytes));
        await using var cache = new AseModelReadCache();
        var footprint = Assert.IsType<Gr2SourceFootprint>(await Gr2SourceFootprint.TryReadAsync(
            item, cache, TestContext.Current.CancellationToken));

        Assert.Equal(codec == Gr2Compression.None, footprint.DecoderWorkingBytes == 0);
        if (codec != Gr2Compression.None) Assert.True(footprint.DecoderWorkingBytes > footprint.ExpandedBytes);
        Assert.Equal(0x58 + 44, Assert.Single(source.Opened).Stream.Position);
    }

    /// <summary>Reusing one occurrence for two read roles still reserves both independently retained expansions.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RepeatedAnimationRoleCountsItsIndependentWorkingSet(bool selectedOutfit)
    {
        var bytes = ModelBytes();
        SetExpansion(bytes, 32 * 1024 * 1024);
        await using var source = new BfbbOutfitTestSource();
        var item = new ModelSourceItem(source, source.Add("models/body.gr2", bytes, "original"));
        await using var cache = new AseModelReadCache();
        using var input = new MemoryStream(bytes, writable: false);
        var options = new Dictionary<string, string>
        {
            [GrannyModelSourceOptions.AnimationSourceOption] = "models/body.gr2",
            [GrannyModelSourceOptions.AnimationOccurrenceOption] = "original"
        };
        if (selectedOutfit)
        {
            source.Add("companions/appearance.gr2", bytes, "companion");
            options[GrannyModelSourceOptions.AnimationSourceOption] = "companions/appearance.gr2";
            options[GrannyModelSourceOptions.AnimationOccurrenceOption] = "companion";
            options[GrannyModelSourceOptions.BfbbOutfitSourceOption] = "companions/appearance.gr2";
            options[GrannyModelSourceOptions.BfbbOutfitOccurrenceOption] = "companion";
        }

        var plan = Assert.IsType<GrannyPreviewMemoryPlan>(await GrannyPreviewMemoryPlan.TryCreateAsync(
            Preview(item, input, cache, options), TestContext.Current.CancellationToken));

        Assert.Equal((selectedOutfit ? 96 : 64) * MiB, plan.Estimate.SourceBytes);
        Assert.Equal((1024 + 512 + (selectedOutfit ? 1024 : 0) + (selectedOutfit ? 96 : 64)) * MiB,
            plan.Estimate.CompanionBytes);
        Assert.Equal(selectedOutfit ? 2 : 1, source.Opened.Count);
    }

    /// <summary>The base and outfit retain separate transient maxima while owned geometry/images/animation stay fully reserved.</summary>
    [Fact]
    public async Task CanvasWorkUsesExactRowsAndIndependentModelRoles()
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = ModelBytes();
        await using var source = new BfbbOutfitTestSource();
        var body = new ModelSourceItem(source, source.Add("models/body.gr2", bytes, "body"));
        var outfit = new ModelSourceItem(source, source.Add("models/coat.gr2", bytes, "coat"));
        await using var cache = new AseModelReadCache();
        using var input = new MemoryStream(bytes, writable: false);
        var options = new Dictionary<string, string>
        {
            [GrannyModelSourceOptions.AnimationSourceOption] = "models/body.gr2",
            [GrannyModelSourceOptions.AnimationOccurrenceOption] = "body",
            [GrannyModelSourceOptions.BfbbOutfitSourceOption] = "models/coat.gr2",
            [GrannyModelSourceOptions.BfbbOutfitOccurrenceOption] = "coat"
        };
        var gate = new ModelMemoryGate(() => new ModelMemorySample(20 * 1024 * MiB));
        var plan = Assert.IsType<GrannyPreviewMemoryPlan>(await GrannyPreviewMemoryPlan.TryCreateAsync(
            Preview(body, input, cache, options), token, gate));
        var baseline = plan.Estimate;
        Assert.Equal(2560 * MiB + 3 * 8192, baseline.CompanionBytes);
        var small = new CanvasInfo(8, 4, 32, TransparencyKind.None, new OmtCanvasInfo(32, 1, 4, "none", 0));
        var large = new CanvasInfo(16, 4, 32, TransparencyKind.None, new OmtCanvasInfo(64, 1, 4, "none", 0));
        // Literal source dimensions, padded rows and the existing encoder coefficients, independently of the production helper.
        const long smallWork = 2 * 60 + 32 * 4 + 8 * 128 + 6 * (128 + 4 + 1 + MiB) + 8 * MiB;
        const long largeWork = 2 * 80 + 64 * 4 + 8 * 256 + 6 * (256 + 4 + 2 + MiB) + 8 * MiB;

        plan.AdmitCanvas(body, large, 80, token);
        plan.AdmitCanvas(body, small, 60, token);
        plan.AdmitCanvas(outfit, small, 60, token);

        Assert.Equal(baseline.SourceBytes, plan.Estimate.SourceBytes);
        Assert.Equal(baseline.CompanionBytes + largeWork + smallWork, plan.Estimate.CompanionBytes);
        Assert.Equal(baseline.RequiredAvailableBytes + largeWork + smallWork, plan.Estimate.RequiredAvailableBytes);
        Assert.True(plan.Estimate.RequiredAvailableBytes < 5 * 1024 * MiB);
        Assert.Equal(2, source.Opened.Count); // Texture admission never reopens the source roles.

        const int entries = 100_000;
        var paletted = small with { Omt = small.Omt! with { PaletteKind = "OmPa", PaletteEntries = entries } };
        plan.AdmitCanvas(outfit, paletted, 60, token);
        Assert.Equal(baseline.CompanionBytes + largeWork + smallWork + 128L * entries, plan.Estimate.CompanionBytes);
    }

    /// <summary>Other codecs keep their previous entire per-model external reservation, regardless of a prior small canvas.</summary>
    [Fact]
    public async Task UnknownTextureRetainsConservativeAllowance()
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = ModelBytes();
        await using var source = new BfbbOutfitTestSource();
        var item = new ModelSourceItem(source, source.Add("model.gr2", bytes));
        await using var cache = new AseModelReadCache();
        using var input = new MemoryStream(bytes, writable: false);
        var plan = Assert.IsType<GrannyPreviewMemoryPlan>(await GrannyPreviewMemoryPlan.TryCreateAsync(
            Preview(item, input, cache), token, new ModelMemoryGate(() => new ModelMemorySample(20 * 1024 * MiB))));
        var baseline = plan.Estimate.CompanionBytes;
        plan.AdmitUnknownTexture(item, token);
        plan.AdmitUnknownTexture(item, token);
        Assert.Equal(baseline + 768 * MiB, plan.Estimate.CompanionBytes);
        Assert.Equal(ModelMemoryEstimate.MinimumAvailableBytes, plan.Estimate.RequiredAvailableBytes);
    }

    /// <summary>Insufficient current capacity refuses before the caller may allocate pixels and never publishes a new estimate.</summary>
    [Fact]
    public async Task StagedPressureRefusesBeforePixelAllocation()
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = ModelBytes();
        await using var source = new BfbbOutfitTestSource();
        var item = new ModelSourceItem(source, source.Add("model.gr2", bytes));
        await using var cache = new AseModelReadCache();
        using var input = new MemoryStream(bytes, writable: false);
        var gate = new ModelMemoryGate(() => new ModelMemorySample(ModelMemoryEstimate.MinimumAvailableBytes - 1),
            new ExpiredAdmissionClock());
        var plan = Assert.IsType<GrannyPreviewMemoryPlan>(await GrannyPreviewMemoryPlan.TryCreateAsync(
            Preview(item, input, cache), token, gate));
        var before = plan.Estimate;
        var allocated = false;
        var info = new CanvasInfo(8, 4, 32, TransparencyKind.None, new OmtCanvasInfo(32, 1, 4, "none", 0));

        Assert.Throws<GrannyPreviewMemoryPlan.PreviewMemoryPressureException>(() =>
        {
            plan.AdmitCanvas(item, info, 60, token);
            allocated = true;
        });

        Assert.False(allocated);
        Assert.Same(before, plan.Estimate);
        Assert.True(plan.AdmissionFailed);
        Assert.Single(source.Opened);
    }

    /// <summary>An original capacity-observer failure escapes optional artwork recovery before any artwork bytes are opened.</summary>
    [Fact]
    public async Task TextureObserverFailureIsNotAnUnreadableCompanion()
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = ModelBytes();
        await using var source = new BfbbOutfitTestSource();
        var item = new ModelSourceItem(source, source.Add("models/body.gr2", bytes));
        source.Add("models/png/art.png", [1, 2, 3]);
        await using var cache = new AseModelReadCache();
        using var input = new MemoryStream(bytes, writable: false);
        var context = Preview(item, input, cache);
        var expected = new IOException("Capacity observer unavailable");
        var plan = Assert.IsType<GrannyPreviewMemoryPlan>(await GrannyPreviewMemoryPlan.TryCreateAsync(
            context, token, new ModelMemoryGate(() => throw expected)));
        cache.SetPreviewMemoryPlan(plan);
        using var textures = new GrannyModelSourceTextures(context, false, token);

        var observed = Assert.Throws<IOException>(() => textures.Resolve("art.bmp"));

        Assert.Same(expected, observed);
        Assert.True(plan.AdmissionFailed);
        Assert.Equal(item.Reference, Assert.Single(source.Opened).Reference);
        Assert.False(source.Disposed);
    }

    /// <summary>A canceled texture stage retains the exact token and does not query machine capacity or mutate the plan.</summary>
    [Fact]
    public async Task CanceledTextureStageDoesNotObserveOrAllocate()
    {
        var bytes = ModelBytes();
        await using var source = new BfbbOutfitTestSource();
        var item = new ModelSourceItem(source, source.Add("model.gr2", bytes));
        await using var cache = new AseModelReadCache();
        using var input = new MemoryStream(bytes, writable: false);
        var observations = 0;
        var gate = new ModelMemoryGate(() => { Interlocked.Increment(ref observations); return new ModelMemorySample(20 * 1024 * MiB); });
        var plan = Assert.IsType<GrannyPreviewMemoryPlan>(await GrannyPreviewMemoryPlan.TryCreateAsync(
            Preview(item, input, cache), TestContext.Current.CancellationToken, gate));
        var before = plan.Estimate;
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();

        var failure = Assert.ThrowsAny<OperationCanceledException>(() => plan.AdmitUnknownTexture(item, canceled.Token));

        Assert.Equal(canceled.Token, failure.CancellationToken);
        Assert.Equal(0, observations);
        Assert.Same(before, plan.Estimate);
    }

    /// <summary>Expires only the insufficient-capacity wait without wall-clock sleeping.</summary>
    private sealed class ExpiredAdmissionClock : TimeProvider
    {
        private long _timestamp;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Interlocked.Add(ref _timestamp, TimeSpan.TicksPerMinute);
    }

    /// <summary>Unsupported versions, header formats, compression and oversized bounded headers retain conservative admission.</summary>
    [Theory]
    [InlineData("version")]
    [InlineData("format")]
    [InlineData("compression")]
    [InlineData("header-size")]
    public async Task UnsupportedHeadersReturnNoContentBasedPlan(string change)
    {
        var bytes = ModelBytes();
        switch (change)
        {
            case "version": Write(bytes, 0x20, 7); break;
            case "format": Write(bytes, 0x14, 1); break;
            case "compression": Write(bytes, 0x58, 3); break;
            case "header-size":
                Array.Resize(ref bytes, 0x58 + 44 * 1500);
                Write(bytes, 0x10, (uint)bytes.Length);
                Write(bytes, 0x24, (uint)bytes.Length);
                Write(bytes, 0x30, 1500);
                break;
        }
        await using var source = new BfbbOutfitTestSource();
        var item = new ModelSourceItem(source, source.Add("model.gr2", bytes));
        await using var cache = new AseModelReadCache();
        using var input = new MemoryStream(bytes, writable: false);

        Assert.Null(await GrannyPreviewMemoryPlan.TryCreateAsync(Preview(item, input, cache),
            TestContext.Current.CancellationToken));
        await cache.DisposeAsync();
        Assert.True(Assert.Single(source.Opened).Stream.Disposed);
        Assert.False(source.Disposed);
    }

    /// <summary>Unknown or unsupported declared extents fall back before any source cursor is opened.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(87L)]
    [InlineData(536870913L)]
    public async Task UnboundedEncodedExtentDoesNotOpenInput(long? length)
    {
        await using var source = new BfbbOutfitTestSource();
        var entry = source.Add("model.gr2", ModelBytes());
        var item = new ModelSourceItem(source, entry with { Length = length });
        await using var cache = new AseModelReadCache();

        Assert.Null(await Gr2SourceFootprint.TryReadAsync(item, cache, TestContext.Current.CancellationToken));
        Assert.Empty(source.Opened);
    }

    /// <summary>The existing expanded-section cap is enforced from the header before a large allocation or decompression.</summary>
    [Fact]
    public async Task ExcessiveDeclaredExpansionIsRejectedWithoutReadingPayload()
    {
        var bytes = ModelBytes();
        SetExpansion(bytes, 512 * 1024 * 1024 + 1);
        await using var source = new BfbbOutfitTestSource();
        var item = new ModelSourceItem(source, source.Add("model.gr2", bytes));
        await using var cache = new AseModelReadCache();

        await Assert.ThrowsAsync<NotSupportedException>(() => Gr2SourceFootprint.TryReadAsync(item, cache,
            TestContext.Current.CancellationToken));
        Assert.Equal(0x58 + 44, Assert.Single(source.Opened).Stream.Position);
    }

    /// <summary>An admitted source cannot grow, shrink or change its expansion declarations before the guarded payload read.</summary>
    [Theory]
    [InlineData("expansion")]
    [InlineData("growth")]
    [InlineData("truncation")]
    public async Task ChangedBytesAreRejectedBeforeParsing(string change)
    {
        var bytes = ModelBytes();
        SetExpansion(bytes, 16 * 1024 * 1024);
        await using var source = new BfbbOutfitTestSource();
        var item = new ModelSourceItem(source, source.Add("model.gr2", bytes));
        await using var cache = new AseModelReadCache();
        var token = TestContext.Current.CancellationToken;
        var footprint = Assert.IsType<Gr2SourceFootprint>(await Gr2SourceFootprint.TryReadAsync(item, cache, token));
        using (var unchanged = new MemoryStream(bytes, writable: false))
            Assert.Equal(bytes, GrannyModelSourceRead.ReadBytes(unchanged, token, footprint));
        var changed = bytes.ToArray();
        if (change == "expansion") SetExpansion(changed, 32 * 1024 * 1024);
        else Array.Resize(ref changed, changed.Length + (change == "growth" ? 1 : -1));
        using var input = new MemoryStream(changed, writable: false);

        Assert.Throws<IOException>(() => GrannyModelSourceRead.ReadBytes(input, token, footprint));
        if (change != "expansion") Assert.Equal(0, input.Position);
    }

    /// <summary>Matching paths, bytes and source IDs cannot substitute another source object, occurrence or encoded extent.</summary>
    [Fact]
    public async Task AdmissionRequiresExactSourceAndOccurrence()
    {
        var bytes = ModelBytes();
        await using var source = new BfbbOutfitTestSource();
        await using var substitute = new BfbbOutfitTestSource();
        var entry = source.Add("models/body.gr2", bytes, "first");
        var item = new ModelSourceItem(source, entry);
        var duplicate = new ModelSourceItem(source, source.Add("models/body.gr2", bytes, "second"));
        var otherSource = new ModelSourceItem(substitute, substitute.Add("models/body.gr2", bytes, "first"));
        var otherExtent = new ModelSourceItem(source, entry with { Length = bytes.LongLength + 1 });
        await using var cache = new AseModelReadCache();
        using var input = new MemoryStream(bytes, writable: false);
        var plan = Assert.IsType<GrannyPreviewMemoryPlan>(await GrannyPreviewMemoryPlan.TryCreateAsync(
            Preview(item, input, cache), TestContext.Current.CancellationToken));

        Assert.Same(plan.Require(item), plan.Require(new ModelSourceItem(source, entry)));
        Assert.Throws<IOException>(() => plan.Require(duplicate));
        Assert.Throws<IOException>(() => plan.Require(otherSource));
        Assert.Throws<IOException>(() => plan.Require(otherExtent));
        Assert.Empty(substitute.Opened);
        Assert.Single(source.Opened);
    }

    /// <summary>Cancellation prevents both header acquisition and a later admitted payload read.</summary>
    [Fact]
    public async Task CancellationDoesNotOpenOrConsumeInput()
    {
        var bytes = ModelBytes();
        await using var source = new BfbbOutfitTestSource();
        var item = new ModelSourceItem(source, source.Add("model.gr2", bytes));
        await using var cache = new AseModelReadCache();
        using var input = new MemoryStream(bytes, writable: false);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => GrannyPreviewMemoryPlan.TryCreateAsync(
            Preview(item, input, cache), cancellation.Token));
        Assert.Empty(source.Opened);
        var footprint = Assert.IsType<Gr2SourceFootprint>(await Gr2SourceFootprint.TryReadAsync(item, cache,
            TestContext.Current.CancellationToken));
        Assert.ThrowsAny<OperationCanceledException>(() => GrannyModelSourceRead.ReadBytes(input, cancellation.Token, footprint));
        Assert.Equal(0, input.Position);
    }

    /// <summary>Borrowed context uses the actual preview-only metadata admission contract.</summary>
    private static ModelReadContext Preview(ModelSourceItem item, Stream input, AseModelReadCache cache,
        IReadOnlyDictionary<string, string>? options = null) =>
        new(item, input, cache, ModelNativeDetail.Metadata, options, purpose: ModelReadPurpose.Preview);

    /// <summary>Uses the existing independent single-section original-container fixture.</summary>
    private static byte[] ModelBytes() => GrannyModelSourceFixture.Encode(
        Gr2BindShearFixture.Create(true, Matrix4x4.Identity));

    /// <summary>Declares synthetic compressed expansion for header-only checks; these bytes must never be decompressed.</summary>
    private static void SetExpansion(byte[] bytes, uint expanded)
    {
        Write(bytes, 0x58, 1);
        Write(bytes, 0x58 + 12, expanded);
    }

    /// <summary>Changes one bounded little-endian fixture header word.</summary>
    private static void Write(byte[] bytes, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset, 4), value);
}
