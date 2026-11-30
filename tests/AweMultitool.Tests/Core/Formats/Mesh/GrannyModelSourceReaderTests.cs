// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Formats.Granny;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Exercises original Granny bytes, virtual source ownership and executable shared conversion with synthetic fixtures.</summary>
public sealed class GrannyModelSourceReaderTests
{
    private static readonly byte[] UnknownPayload = [9, 8, 7];
    /// <summary>The same registry used by GUI and CLI recognizes actual content and retains exact input occurrences.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RegisteredProbeUsesContentAndReportsInspectionCapability(bool secondGeneration)
    {
        var bytes = ModelBytes(secondGeneration);
        var entry = new AssetEntry(new AssetReference("fixture", "misnamed.bin", "entry-8"), bytes.Length);
        var registry = ModelWorkflow.CreateReaders();
        var expected = secondGeneration ? "awt.gr2" : "awt.grn";
        var reader = registry.GetReader(expected);
        var probe = reader.Probe(new ModelSourceCandidate(entry, bytes, true));
        Assert.Equal(ModelProbeKind.Supported, probe.Kind);
        Assert.Equal(ModelProbeConfidence.Confirmed, probe.Confidence);
        Assert.True(reader.SupportsInspectionWithoutPixelDecoding);
        Assert.Equal(expected, registry.Probe(new ModelSourceCandidate(entry, bytes, true),
            TestContext.Current.CancellationToken).Reader!.FormatId);
        Assert.Equal(ModelProbeKind.NotAModel, reader.Probe(new ModelSourceCandidate(entry, "random"u8, true)).Kind);
    }

    /// <summary>Known Granny 2 signatures never misreport unsupported revisions as another format.</summary>
    [Fact]
    public void Granny2ProbeRejectsUnsupportedRevision()
    {
        var bytes = ModelBytes(true);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0x20), 7);
        var entry = new AssetEntry(new AssetReference("fixture", "model.gr2"), bytes.Length);
        Assert.Equal(ModelProbeKind.Unsupported, new Gr2ModelSourceReader().Probe(new(entry, bytes, true)).Kind);
    }

    /// <summary>Source reads retain complete geometry, skin influence domains, original bytes and independent occurrence identity.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReadsOwnedSceneAndFullOriginalSourceWithoutTakingSourceOwnership(bool secondGeneration)
    {
        var bytes = ModelBytes(secondGeneration);
        var original = (byte[])bytes.Clone();
        await using var source = new GrannyModelSourceTestSource();
        var entry = source.Add("virtual/model.bin", bytes, "archive-entry-7");
        var item = new ModelSourceItem(source, entry);
        using var input = new MemoryStream(bytes, writable: false);
        await using var cache = new AseModelReadCache();
        var result = Reader(secondGeneration).Read(item, new ModelReadContext(item, input, cache, ModelNativeDetail.Full,
            Units()), TestContext.Current.CancellationToken);
        Assert.True(input.CanRead);
        Assert.False(source.Disposed);
        Assert.Empty(source.Opened);
        Assert.Equal(entry.Reference.ToString(), result.Document.SourceIdentity);
        Assert.Equal(entry.Reference, result.Coverage.Source);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(original)), result.Document.SourceProvenance!.Sha256);
        Assert.Equal(.01, result.Document.Units!.MetersPerUnit);
        var primitive = Assert.Single(Assert.Single(result.Document.Meshes).Primitives);
        Assert.Equal(3, primitive.Indices.Count);
        Assert.NotNull(primitive.SkinInfluences);
        Assert.NotEmpty(result.Document.Skins);
        Assert.Empty(result.Document.Animations);
        var raw = Assert.Single(result.Document.NativeStates, row => row.Kind == "awt.granny.raw");
        Assert.Equal(entry.Reference, raw.SourceLocation!.AssetReference);
        Assert.Equal(original, raw.CopyRawContent());
        Assert.Equal(0, result.Coverage.DroppedCount);
        Assert.Contains(result.Document.Diagnostics, diagnostic => diagnostic.Code == "awt.granny.source-interpretation");
        bytes.AsSpan().Clear();
        Assert.Equal(original, raw.CopyRawContent());
        Assert.NotEqual(Vector3.Zero, primitive.Vertices[1].Position);
    }

    /// <summary>Adding an unknown original tag raises the census denominator and keeps its exact payload.</summary>
    [Fact]
    public async Task Granny1CensusIncludesUnknownSourceRecords()
    {
        var file = GrnModelBuilderTests.BoneModel([GrnModelBuilderTests.BonePayload(0)]);
        var extended = new GrannyFile
        {
            Name = file.Name,
            Sections = [new GrannySection
        { Tag = file.Sections[0].Tag, Records = [.. file.Sections[0].Records,
            new GrannyRecord { Tag = 0xca5e7777, DescendantCount = 0, Payload = UnknownPayload }] }]
        };
        await using var source = new GrannyModelSourceTestSource();
        var baseline = await ReadAsync(source, source.Add("base.grn", GrannyModelSourceFixture.Encode(file)));
        var result = await ReadAsync(source, source.Add("extra.grn", GrannyModelSourceFixture.Encode(extended)));
        Assert.Equal(baseline.Coverage.TotalCount + 1, result.Coverage.TotalCount);
        var unknown = Assert.Single(result.Coverage.Elements, element => element.Kind == "tag:ca5e7777");
        Assert.Equal(ModelSourceCoverageKind.NativeOnly, result.Coverage.GetClassification(unknown.Identity).Kind);
        Assert.Equal(1, result.Coverage.DroppedCount);
        Assert.Contains(result.Document.NativeStates, row => row.Kind == "awt.grn.appearance-record" &&
            row.CopyRawContent().AsSpan().SequenceEqual(UnknownPayload));
    }

    /// <summary>Self-contained animation remains opt-in; selecting it retains native matrix behavior.</summary>
    [Fact]
    public async Task OwnAnimationIsExplicitAndPreservesMatrixTracks()
    {
        var last = Matrix4x4.Identity;
        last.M21 = .5f;
        var clip = GrnScaleShearAnimationTests.Source(1, Matrix4x4.Identity, last);
        var bytes = GrannyModelSourceFixture.Encode(GrnModelBuilderTests.BoneModel([GrnModelBuilderTests.BonePayload(0)], clip));
        await using var source = new GrannyModelSourceTestSource();
        var entry = source.Add("body.grn", bytes);
        Assert.Empty((await ReadAsync(source, entry)).Document.Animations);
        var options = Units();
        options.Add(GrannyModelSourceOptions.OwnAnimationOption, "true");
        var selected = await ReadAsync(source, entry, options);
        Assert.Single(selected.Document.Animations);
        Assert.Single(selected.Document.Animations[0].MatrixTracks);
    }

    /// <summary>Exact root paths and explicit archive occurrences override basename sibling preference without opening an input.</summary>
    [Fact]
    public async Task ExplicitAnimationKeepsRootAndDuplicateOccurrenceIdentity()
    {
        await using var source = new GrannyModelSourceTestSource();
        var model = source.Add("models/body.grn", []);
        var root = source.Add("idle.grn", [], "root-1");
        var sibling = source.Add("models/idle.grn", [], "sibling");
        var other = source.Add("idle.grn", [], "root-2");
        var item = new ModelSourceItem(source, model);
        using var input = new MemoryStream();
        await using var cache = new AseModelReadCache();
        // Captures one explicit path and optional occurrence under the same borrowed model.
        ModelReadContext Context(string path, string? occurrence = null) => new(item, input, cache,
            appOptions: occurrence is null ? new Dictionary<string, string> { [GrannyModelSourceOptions.AnimationSourceOption] = path }
                : new Dictionary<string, string>
                {
                    [GrannyModelSourceOptions.AnimationSourceOption] = path,
                    [GrannyModelSourceOptions.AnimationOccurrenceOption] = occurrence
                });
        Assert.Equal(sibling.Reference, GrannyModelSourceOptions.ResolveAnimation(Context("idle.grn"), TestContext.Current.CancellationToken)!.Reference);
        Assert.Throws<InvalidDataException>(() => GrannyModelSourceOptions.ResolveAnimation(Context("./idle.grn"), TestContext.Current.CancellationToken));
        Assert.Equal(root.Reference, GrannyModelSourceOptions.ResolveAnimation(Context("./idle.grn", "root-1"), TestContext.Current.CancellationToken)!.Reference);
        Assert.Equal(other.Reference, GrannyModelSourceOptions.ResolveAnimation(Context("./idle.grn", "root-2"), TestContext.Current.CancellationToken)!.Reference);
        Assert.Empty(source.Opened);
    }

    /// <summary>Explicit folders avoid unrelated source trees while retaining exact archive-occurrence disambiguation.</summary>
    [Theory]
    [InlineData("clips/idle.grn")]
    [InlineData(".\\clips\\idle.grn")]
    public async Task ExplicitAnimationScopesMetadataToItsContainingFolder(string path)
    {
        await using var source = new GrannyModelSourceTestSource();
        var model = source.Add("models/body.grn", []);
        var selected = source.Add("clips/idle.grn", [], "chosen");
        source.Add("clips/idle.grn", [], "other");
        source.Add("clips/nested/idle.grn", [], "nested");
        for (var index = 0; index < 256; index++) source.Add($"unrelated/{index}/idle.grn", []);
        source.Add("clips-neighbor/idle.grn", []);
        using var input = new MemoryStream();
        await using var cache = new AseModelReadCache();
        var context = new ModelReadContext(new ModelSourceItem(source, model), input, cache,
            appOptions: new Dictionary<string, string>
            {
                [GrannyModelSourceOptions.AnimationSourceOption] = path,
                [GrannyModelSourceOptions.AnimationOccurrenceOption] = "chosen"
            });
        Assert.Equal(selected.Reference, GrannyModelSourceOptions.ResolveAnimation(context,
            TestContext.Current.CancellationToken)!.Reference);
        Assert.Equal("clips", Assert.Single(source.EnumeratedPrefixes));
        Assert.Equal(3, source.EnumeratedEntries);
        Assert.Empty(source.Opened);
    }

    /// <summary>Granny 2 external clips use the selected source, retain independent native packets and never reopen the model.</summary>
    [Fact]
    public async Task Granny2ExternalAnimationKeepsItsOriginalOccurrenceAndClip()
    {
        await using var source = new GrannyModelSourceTestSource();
        var modelBytes = ModelBytes(true);
        var model = source.Add("models/body.gr2", modelBytes, "model-entry");
        var animation = source.Add("clips/idle.gr2", Gr2RootPlacementFixture.Create(), "clip-entry");
        var item = new ModelSourceItem(source, model);
        using var input = new MemoryStream(modelBytes, writable: false);
        await using var cache = new AseModelReadCache();
        var options = Units();
        options.Add(GrannyModelSourceOptions.AnimationSourceOption, "clips/idle.gr2");
        options.Add(GrannyModelSourceOptions.AnimationOccurrenceOption, "clip-entry");
        var result = new Gr2ModelSourceReader().Read(item, new ModelReadContext(item, input, cache,
            ModelNativeDetail.Full, options), TestContext.Current.CancellationToken);
        Assert.Single(result.Document.Animations);
        Assert.Equal(new[] { animation.Reference }, source.Opened);
        Assert.Contains(result.Document.NativeStates, row => row.Kind == "awt.granny.source" &&
            row.SourceLocation?.AssetReference == animation.Reference);
        Assert.Contains(result.Document.NativeStates, row => row.Kind == "awt.gr2.appearance-section" &&
            row.PayloadJson.Contains("\"role\":\"animation\"", StringComparison.Ordinal));
        Assert.True(input.CanRead);
    }

    /// <summary>Malformed section counts fail before the legacy parser can allocate an attacker-sized tag array.</summary>
    [Fact]
    public async Task Granny1RejectsOversizedTableBeforePreparation()
    {
        var bytes = ModelBytes(false);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0x44), uint.MaxValue);
        await using var source = new GrannyModelSourceTestSource();
        var entry = source.Add("bad.grn", bytes);
        await Assert.ThrowsAsync<InvalidDataException>(() => ReadAsync(source, entry));
        Assert.False(source.Disposed);
    }

    /// <summary>Other registered formats cannot silently ignore an explicit Granny-only animation request.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AseAndOmtRejectGrannyOptions(bool omt)
    {
        await using var source = new GrannyModelSourceTestSource();
        var item = new ModelSourceItem(source, source.Add("irrelevant.bin", []));
        using var input = new MemoryStream();
        await using var cache = new AseModelReadCache();
        var options = Units();
        options.Add(GrannyModelSourceOptions.OwnAnimationOption, "false");
        IModelSourceReader reader = omt ? new OmtModelSourceReader() : new AseModelSourceReader();
        Assert.Throws<ArgumentException>(() => reader.Read(item,
            new ModelReadContext(item, input, cache, appOptions: options), TestContext.Current.CancellationToken));
    }

    /// <summary>Granny 2 inspection retains complete untextured geometry while leaving borrowed input and source open.</summary>
    [Fact]
    public async Task Granny2InspectionRetainsGeometryAndBorrowedOwnership()
    {
        await using var source = new GrannyModelSourceTestSource();
        var entry = source.Add("model.gr2", ModelBytes(true));
        var item = new ModelSourceItem(source, entry);
        using var input = new MemoryStream(ModelBytes(true), writable: false);
        await using var cache = new AseModelReadCache();
        var result = Reader(true).Read(item,
            new ModelReadContext(item, input, cache, purpose: ModelReadPurpose.Inspection), TestContext.Current.CancellationToken);
        Assert.Equal(3, Assert.Single(Assert.Single(result.Document.Meshes).Primitives).Indices.Count);
        Assert.NotEmpty(result.Document.Skins);
        Assert.Equal(SceneValueProvenance.Unknown, result.Document.Units!.Provenance);
        Assert.Equal(entry.Reference, result.Coverage.Source);
        Assert.Empty(source.Opened);
        Assert.False(source.Disposed);
        Assert.True(input.CanRead);
    }

    /// <summary>Cancellation fails before either generation consumes its borrowed payload.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationDoesNotRead(bool secondGeneration)
    {
        await using var source = new GrannyModelSourceTestSource();
        var entry = source.Add("model.bin", ModelBytes(secondGeneration));
        var item = new ModelSourceItem(source, entry);
        using var input = new MemoryStream(ModelBytes(secondGeneration), writable: false);
        await using var cache = new AseModelReadCache();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await cancellation.CancelAsync();
        Assert.ThrowsAny<OperationCanceledException>(() => Reader(secondGeneration).Read(item,
            new ModelReadContext(item, input, cache, appOptions: Units()), cancellation.Token));
        Assert.Equal(0, input.Position);
        Assert.True(input.CanRead);
    }

    /// <summary>The real workflow request, registry, writer, cache and memory gate produce an actual GLB for both original inputs.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RegisteredReadersExecuteThroughSharedConversion(bool secondGeneration)
    {
        await using var source = new GrannyModelSourceTestSource();
        var entry = source.Add("original.bin", ModelBytes(secondGeneration), "selected");
        var directory = Path.Combine(Path.GetTempPath(), "awe-granny-reader-" + Guid.NewGuid().ToString("N"));
        var output = Path.Combine(directory, "converted.glb");
        var input = ModelInputItem.File(new ModelSourceItem(source, entry), Path.Combine(directory, "original.bin"));
        var request = ModelWorkflow.CreateConversionRequest([input], output, new ModelConvertOptions("glb", 1, false), .01,
            cancellationToken: TestContext.Current.CancellationToken);
        var readers = ModelWorkflow.CreateReaders();
        var writers = ModelWorkflow.CreateWriters();
        // Deterministic observer exercises the production admission policy without depending on the test host's RAM.
        var memory = new ModelMemoryGate(() => new ModelMemorySample(64L * 1024 * 1024 * 1024));
        try
        {
            var result = await new ModelConvertOperation(new ModelOutputPlanner(readers, writers), writers, memory)
                .ExecuteAsync(request, TestContext.Current.CancellationToken);
            var converted = Assert.Single(result.Items);
            Assert.True(converted.Outcome == ModelItemOutcome.Converted,
                $"Expected Converted, received {converted.Outcome}: {converted.Reason}");
            Assert.True(converted.BytesWritten > 20, converted.Reason);
            Assert.NotNull(converted.Coverage);
            Assert.NotNull(converted.Memory);
            var bytes = await File.ReadAllBytesAsync(output, TestContext.Current.CancellationToken);
            Assert.True(bytes.AsSpan().StartsWith("glTF"u8));
            Assert.False(source.Disposed);
            Assert.All(source.Opened, reference => Assert.Equal(entry.Reference, reference));
        }
        finally
        {
            if (File.Exists(output)) File.Delete(output);
            if (Directory.Exists(directory)) Directory.Delete(directory);
        }
    }

    /// <summary>Unknown input sizes and explicit animation options receive distinct conservative admission estimates.</summary>
    [Fact]
    public async Task RequestCapturesOptionsAndEstimatesUnknownSourceAndExternalAnimation()
    {
        await using var source = new GrannyModelSourceTestSource();
        var item = ModelInputItem.File(new ModelSourceItem(source, new AssetEntry(new(source.Id, "unknown.bin"), null)),
            Path.Combine(Path.GetTempPath(), "unknown.bin"));
        var options = new Dictionary<string, string> { [GrannyModelSourceOptions.AnimationSourceOption] = "./idle.grn" };
        var output = Path.Combine(Path.GetTempPath(), "unused.glb");
        var ordinary = ModelWorkflow.CreateConversionRequest([item], output, new ModelConvertOptions("glb", 1, false), .01,
            cancellationToken: TestContext.Current.CancellationToken);
        var selected = ModelWorkflow.CreateConversionRequest([item], output, new ModelConvertOptions("glb", 1, false), .01,
            null, options, TestContext.Current.CancellationToken);
        options.Clear();
        Assert.Equal(GrannyModelLoader.MaximumSourceBytes, ordinary.EstimateMemory(item).SourceBytes);
        Assert.Equal(8L * GrannyModelLoader.MaximumSourceBytes,
            selected.EstimateMemory(item).RequiredAvailableBytes - ordinary.EstimateMemory(item).RequiredAvailableBytes);
        Assert.Equal("./idle.grn", selected.AppOptions[GrannyModelSourceOptions.AnimationSourceOption]);
        Assert.Throws<ArgumentException>(() => ModelWorkflow.CreateConversionRequest([item], output,
            new ModelConvertOptions("glb", 1, false), .01, null,
            new Dictionary<string, string> { [AseModelUnits.OptionName] = "3" }, TestContext.Current.CancellationToken));
    }

    /// <summary>Builds real original bytes from existing independently authored triangle and rig fixtures.</summary>
    private static byte[] ModelBytes(bool secondGeneration) => secondGeneration
        ? GrannyModelSourceFixture.Encode(Gr2BindShearFixture.Create(true, Matrix4x4.Identity))
        : GrannyModelSourceFixture.Encode(GrnModelBuilderTests.BoneModel([GrnModelBuilderTests.BonePayload(0)]));

    /// <summary>Selects only the generation under test, independently of its misleading filename.</summary>
    private static IModelSourceReader Reader(bool secondGeneration) => secondGeneration ? new Gr2ModelSourceReader() : new GrnModelSourceReader();

    /// <summary>Supplies an explicit caller-owned source-scale assumption for conversion.</summary>
    private static Dictionary<string, string> Units() => new() { [AseModelUnits.OptionName] = ".01" };

    /// <summary>Runs a metadata-detail conversion read under ordinary caller-owned source, stream and cache lifetimes.</summary>
    private static async Task<ModelReadResult> ReadAsync(GrannyModelSourceTestSource source, AssetEntry entry,
        IReadOnlyDictionary<string, string>? options = null)
    {
        var item = new ModelSourceItem(source, entry);
        await using var stream = await item.OpenReadAsync(TestContext.Current.CancellationToken);
        await using var cache = new AseModelReadCache();
        return new GrnModelSourceReader().Read(item, new ModelReadContext(item, stream, cache, appOptions: options ?? Units()),
            TestContext.Current.CancellationToken);
    }
}
