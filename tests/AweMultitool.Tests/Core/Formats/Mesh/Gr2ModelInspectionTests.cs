// SPDX-License-Identifier: 0BSD
using System.Security.Cryptography;
using System.Text.Json;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Inspection;
using Slfx77.Multitool.Core.Models.Sources;
using Slfx77.Multitool.Media.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Exercises original Granny 2 inspection through the production reader and shared executable operation.</summary>
public sealed class Gr2ModelInspectionTests
{
    private static readonly int[] ExternalCandidateIndices = [0, 1];

    /// <summary>Inspection retains independent repeated-name rigs and placements with the same geometry as conversion.</summary>
    [Fact]
    public async Task UntexturedInspectionPreservesAllPlacementsAndBorrowedOwnership()
    {
        var bytes = GrannyModelSourceFixture.Encode(Gr2ModelAppearanceBuilderTests.MultipleModels(true));
        var original = (byte[])bytes.Clone();
        await using var source = new GrannyModelSourceTestSource();
        var item = new ModelSourceItem(source, source.Add("models/actor.bin", bytes, "entry-7"));
        using var inspectionInput = new MemoryStream(bytes, writable: false);
        using var conversionInput = new MemoryStream(bytes, writable: false);
        await using var inspectionCache = new AseModelReadCache();
        await using var conversionCache = new AseModelReadCache();
        var reader = new Gr2ModelSourceReader();
        var actual = reader.Read(item, new ModelReadContext(item, inspectionInput, inspectionCache,
            ModelNativeDetail.Full, purpose: ModelReadPurpose.Inspection), TestContext.Current.CancellationToken);
        var expected = reader.Read(item, new ModelReadContext(item, conversionInput, conversionCache,
            appOptions: new Dictionary<string, string> { [AseModelUnits.OptionName] = ".01" }),
            TestContext.Current.CancellationToken);

        Assert.Equal(2, actual.Document.Meshes.Count);
        Assert.Equal(2, actual.Document.Skins.Count);
        Assert.Empty(actual.Document.Skins[0].JointNodeIndices.Intersect(actual.Document.Skins[1].JointNodeIndices));
        for (var index = 0; index < actual.Document.Meshes.Count; index++)
        {
            var geometry = Assert.Single(actual.Document.Meshes[index].Primitives);
            var converted = Assert.Single(expected.Document.Meshes[index].Primitives);
            Assert.Equal(converted.Vertices, geometry.Vertices);
            Assert.Equal(converted.Indices, geometry.Indices);
            Assert.Equal(converted.SkinInfluences!.JointIndices, geometry.SkinInfluences!.JointIndices);
            Assert.Equal(converted.SkinInfluences.Weights, geometry.SkinInfluences.Weights);
            Assert.Equal(expected.Document.Skins[index].InverseBindMatrices, actual.Document.Skins[index].InverseBindMatrices);
        }
        Assert.Equal(expected.Document.Nodes.Select(node => node.LocalTransform),
            actual.Document.Nodes.Select(node => node.LocalTransform));
        Assert.All(actual.Document.Materials, material => Assert.Null(material.Source?.RequiredPreparation));
        Assert.Equal(SceneValueProvenance.Unknown, actual.Document.Units!.Provenance);
        Assert.Equal(item.Reference, actual.Coverage.Source);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(original)), actual.Document.SourceProvenance!.Sha256);
        Assert.Equal(0, actual.Coverage.DroppedCount);
        Assert.True(inspectionInput.CanRead);
        Assert.False(source.Disposed);
        Assert.Empty(source.Opened);
        bytes.AsSpan().Clear();
        Assert.Equal(original, Assert.Single(actual.Document.NativeStates, state => state.Kind == "awt.granny.raw").CopyRawContent());
    }

    /// <summary>Raw, S3TC and proprietary bodies remain exact source parts even when too short for a pixel decoder.</summary>
    /// <param name="encoding">The original reflected encoding selector, with no inferred decoder support.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task MalformedPixelBodiesDoNotBlockInspection(int encoding)
    {
        var bytes = GrannyModelSourceFixture.Encode(Gr2ModelAppearanceBuilderTests.TexturedModel(encoding, [0xfe]));
        await using var source = new GrannyModelSourceTestSource();
        var item = new ModelSourceItem(source, source.Add("actor.gr2", bytes, "entry-9"));
        using var input = new MemoryStream(bytes, writable: false);
        await using var cache = new AseModelReadCache();
        var result = new Gr2ModelSourceReader().Read(item, new ModelReadContext(item, input, cache,
            purpose: ModelReadPurpose.Inspection), TestContext.Current.CancellationToken);

        var image = Assert.Single(result.Document.Images);
        Assert.Equal("awt.gr2.texture-mip", image.Source!.Container);
        Assert.Equal(new byte[] { 0xfe }, image.Source.Original!.CopyContent());
        Assert.Equal(0, image.ByteLength);
        Assert.Null(image.Source.StandardPayload);
        Assert.Null(image.Source.Derivation);
        Assert.Equal(item.Reference.ToString(), image.Source.Location!.SourceIdentity);
        using var metadata = JsonDocument.Parse(image.ExtrasJson!);
        Assert.Equal(encoding, metadata.RootElement.GetProperty("declaredEncoding").GetInt32());
        Assert.Equal(0, metadata.RootElement.GetProperty("imageOrdinal").GetInt32());
        Assert.Equal(0, metadata.RootElement.GetProperty("mipOrdinal").GetInt32());
        Assert.Equal(1, metadata.RootElement.GetProperty("textureAddress").GetProperty("section").GetInt32());
        Assert.Single(result.Document.Meshes);
        Assert.Single(result.Document.Skins);
        Assert.Equal("awt.gr2.material-preparation", Assert.Single(result.Document.Materials).Source!.RequiredPreparation!.Code);
        Assert.Throws<NotSupportedException>(() => SceneValidation.RequirePreparedMaterials(result.Document,
            TestContext.Current.CancellationToken));
        Assert.Empty(source.Opened);
        Assert.True(input.CanRead);
    }

    /// <summary>External candidates keep occurrence identity and precedence separately from embedded image/mip constituents.</summary>
    [Fact]
    public async Task ExternalCandidatesAndEmbeddedConstituentsRemainSeparate()
    {
        var bytes = GrannyModelSourceFixture.Encode(Gr2ModelAppearanceBuilderTests.TexturedModel(3, [0xfe]));
        await using var source = new GrannyModelSourceTestSource();
        var item = new ModelSourceItem(source, source.Add("models/actor.gr2", bytes, "model-entry"));
        var preferred = source.Add("png/authored.png", [1, 2, 3], "preferred-entry");
        var alternate = source.Add("authored.png", [4, 5], "alternate-entry");
        using var input = new MemoryStream(bytes, writable: false);
        await using var cache = new AseModelReadCache();
        var result = new Gr2ModelSourceReader().Read(item, new ModelReadContext(item, input, cache,
            purpose: ModelReadPurpose.Inspection), TestContext.Current.CancellationToken);

        Assert.Equal(3, result.Document.Images.Count);
        Assert.Equal(new[] { preferred.Reference, alternate.Reference }, source.Opened);
        Assert.Equal(preferred.Reference, result.Document.Images[0].Source!.Location!.AssetReference);
        Assert.Equal(alternate.Reference, result.Document.Images[1].Source!.Location!.AssetReference);
        var group = Assert.Single(result.Document.NativeStates, state => state.Kind == "awt.gr2.texture-group");
        using var mapping = JsonDocument.Parse(group.PayloadJson);
        Assert.Equal(ExternalCandidateIndices, mapping.RootElement.GetProperty("externalCandidates").EnumerateArray()
            .Select(row => row.GetProperty("imageIndex").GetInt32()));
        Assert.Equal(2, Assert.Single(mapping.RootElement.GetProperty("embeddedConstituents").EnumerateArray())
            .GetProperty("imageIndex").GetInt32());
        Assert.Equal("unresolved", mapping.RootElement.GetProperty("selection").GetString());
        await source.DisposeAsync();
        Assert.Equal(new byte[] { 1, 2, 3 }, result.Document.Images[0].Source!.Original!.CopyContent());
        Assert.Equal(new byte[] { 0xfe }, result.Document.Images[2].Source!.Original!.CopyContent());
    }

    /// <summary>The executable inspection path completes independently of an explicitly rejected writer plan.</summary>
    /// <param name="requestWriter">Whether to include the real GLB writer's unresolved-material admission.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SharedInspectionReportsPreparationWithoutDecoding(bool requestWriter)
    {
        var bytes = GrannyModelSourceFixture.Encode(Gr2ModelAppearanceBuilderTests.TexturedModel(3, [0xfe]));
        await using var source = new GrannyModelSourceTestSource();
        var item = new ModelSourceItem(source, source.Add("model.gr2", bytes, "selected"));
        var input = ModelInputItem.File(item, Path.Combine(Path.GetTempPath(), "inspection-model.gr2"));
        var request = new ModelInfoRequest(input, _ => new AseModelReadCache(),
            _ => new ModelMemoryEstimate(bytes.Length, 0, "Bounded synthetic source; no external companion payloads."),
            writers: requestWriter ? [new ModelConvertOptions("glb")] : []);
        var operation = new ModelInfoOperation(ModelWorkflow.CreateReaders(), new ModelWriterRegistry([new ModelGlbWriter()]),
            new ModelMemoryGate(() => new ModelMemorySample(64L * 1024 * 1024 * 1024)));

        var result = await operation.ExecuteAsync(request, TestContext.Current.CancellationToken);

        Assert.True(result.Status == ModelInfoStatus.Completed, result.Reason);
        Assert.NotNull(result.Document);
        Assert.Equal(3, result.Document.Vertices);
        Assert.Single(result.Document.Textures);
        Assert.Equal("awt.gr2.material-preparation",
            Assert.Single(result.Document.MaterialPreparationRequirements).Requirement.Code);
        Assert.Null(result.CleanupFailure);
        Assert.Null(result.UnretiredInput);
        Assert.Null(result.UnretiredCache);
        Assert.False(source.Disposed);
        if (requestWriter)
        {
            Assert.Contains("awt.gr2.material-preparation", Assert.Single(result.Writers).Failure!, StringComparison.Ordinal);
            Assert.Equal(1, result.ExitCode);
        }
        else
        {
            Assert.Empty(result.Writers);
            Assert.Equal(0, result.ExitCode);
        }
    }
}
