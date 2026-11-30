// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Formats.Granny;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks embedded animation reporting independently of successful clip decoding and selected pose preparation.</summary>
public sealed class Gr2SourceAnimationSelectionTests
{
    /// <summary>Default and explicit bind pose preserve unsupported clip bytes while reporting every original ordinal.</summary>
    /// <param name="own">An omitted choice or the existing explicit false option.</param>
    /// <param name="selection">The exact expected selection metadata.</param>
    [Theory]
    [InlineData(null, "default-bind-pose")]
    [InlineData("false", "explicit-bind-pose")]
    public async Task UnselectedUnsupportedClipsAreCountedWithoutDecoding(string? own, string selection)
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = ModelBytes(2, unsupportedClip: true);
        var tree = Gr2TypeTree.Parse(Gr2Container.Parse(bytes, "model.gr2"));
        Assert.Throws<InvalidDataException>(() => Gr2AnimationReader.Read(tree));
        var result = await ReadAsync(bytes, token, own);
        Assert.Empty(result.Document.Animations);
        var metadata = Selection(result.Document);
        Assert.Equal(2, metadata["declaredEmbeddedClipCount"]!.GetValue<int>());
        Assert.Equal(2, metadata["unselectedEmbeddedClipCount"]!.GetValue<int>());
        Assert.Equal(0, metadata["selectedClipCount"]!.GetValue<int>());
        Assert.Equal(selection, metadata["selection"]!.GetValue<string>());
        Assert.Equal("counted", metadata["declarationStatus"]!.GetValue<string>());
        var clips = result.Coverage.Elements.Where(static element => element.Kind == "declared-root-animation").ToArray();
        Assert.Equal(2, clips.Length);
        Assert.Equal("root:Animations/0", clips[0].Identity);
        Assert.Equal("root:Animations/1", clips[1].Identity);
        foreach (var clip in clips)
        {
            var row = result.Coverage.GetClassification(clip.Identity);
            Assert.Equal(ModelSourceCoverageKind.NativeOnly, row.Kind);
            Assert.Contains("not selected", row.Reason, StringComparison.Ordinal);
            Assert.Contains(selection, row.Reason, StringComparison.Ordinal);
        }
        Assert.Contains("declares 2 embedded", result.Coverage.CensusEvidence, StringComparison.Ordinal);
        Assert.Contains(result.Document.Diagnostics, static row => row.Code == "awt.gr2.animations-unselected");
        Assert.Equal(bytes, Assert.Single(result.Document.NativeStates, static row => row.Kind == "awt.granny.raw").CopyRawContent());
    }

    /// <summary>Both absent and explicitly empty root arrays establish zero without inventing a clip census row or omission warning.</summary>
    /// <param name="count">An absent declaration or an authored zero count.</param>
    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public async Task EmptyOriginalAnimationDeclarationIsRecorded(int? count)
    {
        var result = await ReadAsync(ModelBytes(count), TestContext.Current.CancellationToken);
        Assert.Empty(result.Document.Animations);
        Assert.Equal(0, Selection(result.Document)["declaredEmbeddedClipCount"]!.GetValue<int>());
        Assert.DoesNotContain(result.Coverage.Elements, static element => element.Kind == "declared-root-animation");
        Assert.DoesNotContain(result.Document.Diagnostics, static row => row.Code == "awt.gr2.animations-unselected");
        Assert.Contains("declares 0 embedded", result.Coverage.CensusEvidence, StringComparison.Ordinal);
    }

    /// <summary>Explicit own selection still parses and retains the original clip, and still rejects its unsupported schema.</summary>
    [Fact]
    public async Task OwnSelectionPreservesTypedClipAndExistingSchemaRefusal()
    {
        var token = TestContext.Current.CancellationToken;
        var result = await ReadAsync(ModelBytes(1), token, "true");
        Assert.Single(result.Document.Animations);
        Assert.Equal(ModelSourceCoverageKind.Typed, result.Coverage.GetClassification("root:Animations/0").Kind);
        var metadata = Selection(result.Document);
        Assert.Equal("own", metadata["selection"]!.GetValue<string>());
        Assert.Equal(1, metadata["selectedClipCount"]!.GetValue<int>());
        Assert.Equal(0, metadata["unselectedEmbeddedClipCount"]!.GetValue<int>());
        Assert.DoesNotContain(result.Document.Diagnostics, static row => row.Code == "awt.gr2.animations-unselected");
        await Assert.ThrowsAsync<InvalidDataException>(() => ReadAsync(ModelBytes(1, unsupportedClip: true), token, "true"));
    }

    /// <summary>An explicit companion remains selected while unsupported embedded originals receive independent native-only dispositions.</summary>
    [Fact]
    public async Task ExternalSelectionRetainsItsOccurrenceAndReportsUnselectedEmbeddedClips()
    {
        var result = await ReadAsync(ModelBytes(2, unsupportedClip: true), TestContext.Current.CancellationToken, external: true);
        Assert.Single(result.Document.Animations);
        var metadata = Selection(result.Document);
        Assert.Equal("external", metadata["selection"]!.GetValue<string>());
        Assert.Equal(2, metadata["declaredEmbeddedClipCount"]!.GetValue<int>());
        Assert.Equal(2, metadata["unselectedEmbeddedClipCount"]!.GetValue<int>());
        Assert.Equal(1, metadata["selectedClipCount"]!.GetValue<int>());
        Assert.Equal(ModelSourceCoverageKind.NativeOnly, result.Coverage.GetClassification("root:Animations/1").Kind);
        Assert.Contains(result.Document.NativeStates, static row => row.Kind == "awt.granny.source" &&
            row.SourceLocation?.AssetReference?.OccurrenceId == "external-clip");
        Assert.Contains(result.Document.Diagnostics, static row => row.Code == "awt.gr2.animations-unselected");
    }

    /// <summary>An unsupported array declaration remains unknown and does not become a false zero or a new bind-pose failure.</summary>
    [Fact]
    public async Task UnsupportedRootDeclarationRemainsUnknown()
    {
        var result = await ReadAsync(ModelBytes(1, unsupportedDeclaration: true), TestContext.Current.CancellationToken);
        Assert.Empty(result.Document.Animations);
        var metadata = Selection(result.Document);
        Assert.Null(metadata["declaredEmbeddedClipCount"]);
        Assert.Null(metadata["unselectedEmbeddedClipCount"]);
        Assert.Equal("unknown", metadata["declarationStatus"]!.GetValue<string>());
        Assert.DoesNotContain(result.Coverage.Elements, static element => element.Kind == "declared-root-animation");
        Assert.Contains("count is unknown", result.Coverage.CensusEvidence, StringComparison.Ordinal);
        Assert.Contains(result.Document.Diagnostics, static row => row.Code == "awt.gr2.animation-declaration-unresolved");
    }

    /// <summary>Independent source-row limits and cancellation remain enforced before an oversized census can be published.</summary>
    [Fact]
    public async Task DeclaredCensusBudgetAndCancellationRemainBounded()
    {
        await Assert.ThrowsAsync<NotSupportedException>(() => ReadAsync(ModelBytes(ModelSourceCoverage.MaximumElements),
            TestContext.Current.CancellationToken));
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();
        await Assert.ThrowsAsync<OperationCanceledException>(() => ReadAsync(ModelBytes(1), canceled.Token));
    }

    /// <summary>Reads one original virtual occurrence through the registered GR2 source adapter without reopening it.</summary>
    /// <param name="bytes">The complete original synthetic model.</param>
    /// <param name="token">The caller's cancellation token.</param>
    /// <param name="own">The existing own-animation option, or null when omitted.</param>
    /// <param name="external">Whether to request the exact external fixture occurrence.</param>
    /// <returns>The owned source result after stream/cache/source disposal.</returns>
    private static async Task<ModelReadResult> ReadAsync(byte[] bytes, CancellationToken token, string? own = null, bool external = false)
    {
        await using var source = new GrannyModelSourceTestSource();
        var entry = source.Add("model.gr2", bytes, "original-model");
        var item = new ModelSourceItem(source, entry);
        var options = new Dictionary<string, string> { [AseModelUnits.OptionName] = "1" };
        if (own is not null) options.Add(GrannyModelSourceOptions.OwnAnimationOption, own);
        if (external)
        {
            source.Add("clips/idle.gr2", Gr2RootPlacementFixture.Create(), "external-clip");
            options.Add(GrannyModelSourceOptions.AnimationSourceOption, "./clips/idle.gr2");
            options.Add(GrannyModelSourceOptions.AnimationOccurrenceOption, "external-clip");
        }
        using var input = new MemoryStream(bytes, writable: false);
        await using var cache = new AseModelReadCache();
        var result = new Gr2ModelSourceReader().Read(item,
            new ModelReadContext(item, input, cache, ModelNativeDetail.Full, options), token);
        Assert.True(input.CanRead);
        Assert.Equal(entry.Reference, result.Coverage.Source);
        Assert.Equal(external ? 1 : 0, source.Opened.Count);
        return result;
    }

    /// <summary>Extracts the exact source-bound reporting record rather than inferring animation presence from prepared output.</summary>
    /// <param name="document">The owned result returned by the original reader.</param>
    /// <returns>The structured immutable selection evidence parsed for assertions.</returns>
    private static JsonObject Selection(ModelDocument document)
    {
        var row = Assert.Single(document.NativeStates, static row => row.Kind == "awt.gr2.animation-selection");
        Assert.Equal("original-model", row.SourceLocation!.AssetReference!.OccurrenceId);
        return JsonNode.Parse(row.PayloadJson)!.AsObject();
    }

    /// <summary>Combines existing independently authored model/clip fixture sections and adds only a root animation declaration.</summary>
    /// <param name="count">An authored declared count, or null to leave the original model root unchanged.</param>
    /// <param name="unsupportedClip">Whether Duration has an unsupported integer schema with the same storage extent.</param>
    /// <param name="unsupportedDeclaration">Whether the root uses an unsupported direct-array declaration.</param>
    /// <returns>Complete encoded bytes; repeated clip references retain distinct original ordinal identities.</returns>
    private static byte[] ModelBytes(int? count, bool unsupportedClip = false, bool unsupportedDeclaration = false)
    {
        var model = Gr2BindShearFixture.Create(true, Matrix4x4.Identity);
        if (count is null) return GrannyModelSourceFixture.Encode(model);
        var original = model.File.Container.Sections[0];
        var clip = Gr2Container.Parse(Gr2RootPlacementFixture.Create(), "clip.gr2").Sections[0];
        var shift = original.Data.Length;
        var data = new byte[shift + clip.Data.Length];
        original.Data.Span.CopyTo(data);
        clip.Data.Span.CopyTo(data.AsSpan(shift));
        clip.Data.Span[..32].CopyTo(data.AsSpan(32));
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(2056), count.Value);
        if (unsupportedDeclaration) BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(32), (uint)Gr2MemberType.ReferenceToArray);
        if (unsupportedClip) BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(shift + 96), (uint)Gr2MemberType.Int32);
        var relocations = original.Relocations.ToList();
        relocations.AddRange(clip.Relocations.Select(row => new Gr2Relocation(shift + row.SourceOffset,
            new Gr2Address(0, shift + row.Target.Offset))));
        foreach (var row in clip.Relocations.Where(static row => row.SourceOffset is 4 or 8))
            relocations.Add(new Gr2Relocation(32 + row.SourceOffset, new Gr2Address(0, shift + row.Target.Offset)));
        relocations.Add(new Gr2Relocation(2060, new Gr2Address(0, shift + 1040)));
        if (count > 1) relocations.Add(new Gr2Relocation(shift + 1044, new Gr2Address(0, shift + 1056)));
        var combined = Gr2TypeTree.Parse(new Gr2Container
        {
            Name = "embedded-animation.gr2",
            HeaderSize = 0,
            HeaderFormat = 0,
            Version = 6,
            TotalSize = data.Length,
            Crc = 0,
            SectionArrayOffset = 0,
            RootTypeDefinition = new Gr2Address(0, 0),
            RootObject = new Gr2Address(0, 2048),
            TypeTag = 0x8000000b,
            ExtraTags = [0u, 0u, 0u, 0u],
            Sections = [new Gr2Section
            {
                Index = 0, Compression = Gr2Compression.None, DataOffset = 0, DataSize = data.Length,
                ExpandedDataSize = data.Length, Alignment = 4, First16Bit = data.Length, First8Bit = data.Length,
                RelocationsOffset = 0, Relocations = relocations, MarshallingOffset = 0, Marshalling = [], Data = data
            }]
        });
        return GrannyModelSourceFixture.Encode(combined);
    }
}
