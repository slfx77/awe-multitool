// SPDX-License-Identifier: 0BSD
using System.Numerics;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Formats.Granny;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks decoded original-source previews without inventing physical units or transferring input ownership.</summary>
public sealed class GrannyModelPreviewPurposeTests
{
    /// <summary>Both generations retain complete conversion geometry and rigs while conversion's explicit-unit gate stays intact.</summary>
    /// <param name="secondGeneration">Whether the original bytes contain a Granny 2 model.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreviewRetainsGeometryAndRigWithUnknownUnits(bool secondGeneration)
    {
        var bytes = secondGeneration
            ? GrannyModelSourceFixture.Encode(Gr2BindShearFixture.Create(true, Matrix4x4.Identity))
            : GrannyModelSourceFixture.Encode(GrnModelBuilderTests.BoneModel([GrnModelBuilderTests.BonePayload(0)]));
        var original = bytes.ToArray();
        await using var source = new GrannyModelSourceTestSource();
        var item = new ModelSourceItem(source, source.Add("models/actor.bin", bytes, "original-entry"));
        using var previewInput = new MemoryStream(bytes, writable: false);
        using var conversionInput = new MemoryStream(bytes, writable: false);
        await using var rejectedCache = new AseModelReadCache();
        await using var previewCache = new AseModelReadCache();
        await using var conversionCache = new AseModelReadCache();
        IModelSourceReader reader = secondGeneration ? new Gr2ModelSourceReader() : new GrnModelSourceReader();
        var token = TestContext.Current.CancellationToken;
        Assert.Throws<NotSupportedException>(() => reader.Read(item,
            new ModelReadContext(item, conversionInput, rejectedCache), token));
        Assert.Equal(0, conversionInput.Position);
        var preview = reader.Read(item, new ModelReadContext(item, previewInput, previewCache,
            purpose: ModelReadPurpose.Preview), token).Document;
        var converted = reader.Read(item, new ModelReadContext(item, conversionInput, conversionCache,
            appOptions: new Dictionary<string, string> { [AseModelUnits.OptionName] = ".01" }), token).Document;

        Assert.Equal(SceneValueProvenance.Unknown, preview.Units!.Provenance);
        Assert.Same(SceneUnits.Unknown, preview.Units);
        Assert.Equal(.01, converted.Units!.MetersPerUnit);
        Assert.Equal(item.Reference.ToString(), preview.SourceIdentity);
        Assert.Equal(converted.Nodes.Select(node => node.LocalTransform), preview.Nodes.Select(node => node.LocalTransform));
        var geometry = Assert.Single(Assert.Single(preview.Meshes).Primitives);
        var expected = Assert.Single(Assert.Single(converted.Meshes).Primitives);
        Assert.Equal(expected.Vertices, geometry.Vertices);
        Assert.Equal(expected.Indices, geometry.Indices);
        Assert.Equal(expected.SkinInfluences!.JointIndices, geometry.SkinInfluences!.JointIndices);
        Assert.Equal(expected.SkinInfluences.Weights, geometry.SkinInfluences.Weights);
        Assert.Equal(converted.Skins[0].InverseBindMatrices, preview.Skins[0].InverseBindMatrices);
        Assert.NotEqual(Vector3.Zero, geometry.Vertices[1].Position);
        var prepared = ModelPreviewPreparation.FromScene(preview, 1, token);
        Assert.Same(preview, prepared.SharedScene);
        Assert.Equal(1, prepared.Triangles);
        Assert.True(previewInput.CanRead);
        Assert.False(source.Disposed);
        Assert.Equal(original, bytes);
        bytes.AsSpan().Clear();
        Assert.NotEqual(Vector3.Zero, geometry.Vertices[1].Position);
    }

    /// <summary>Preview resolves the original companion's pixels while inspection retains the same bytes without claiming prepared materials.</summary>
    [Fact]
    public async Task PreviewDecodesExternalArtAndInspectionRemainsEncoded()
    {
        var bytes = GrannyModelSourceFixture.Encode(Gr2ModelAppearanceBuilderTests.TexturedModel(3, [0xfe]));
        byte[] pixels = [31, 71, 193, 255, 91, 27, 201, 128];
        var art = ImageWriter.WritePngToMemory(2, 1, pixels);
        var original = art.ToArray();
        await using var source = new GrannyModelSourceTestSource();
        var item = new ModelSourceItem(source, source.Add("models/actor.gr2", bytes, "model-entry"));
        var companion = source.Add("png/authored.png", art, "art-entry");
        using var previewInput = new MemoryStream(bytes, writable: false);
        using var inspectionInput = new MemoryStream(bytes, writable: false);
        await using var previewCache = new AseModelReadCache();
        await using var inspectionCache = new AseModelReadCache();
        var reader = new Gr2ModelSourceReader();
        var token = TestContext.Current.CancellationToken;
        var preview = reader.Read(item, new ModelReadContext(item, previewInput, previewCache,
            purpose: ModelReadPurpose.Preview), token).Document;
        var inspection = reader.Read(item, new ModelReadContext(item, inspectionInput, inspectionCache,
            purpose: ModelReadPurpose.Inspection), token).Document;

        SceneValidation.RequirePreparedMaterials(preview, token);
        Assert.Null(Assert.Single(preview.Materials).Source?.RequiredPreparation);
        Assert.NotNull(Assert.Single(inspection.Materials).Source?.RequiredPreparation);
        var image = Assert.Single(preview.Images);
        using var decoded = Image.Load<Rgba32>(image.CopyContent());
        var actual = new byte[pixels.Length];
        decoded.CopyPixelDataTo(actual);
        Assert.Equal(pixels, actual);
        Assert.All(inspection.Images, encoded => Assert.Equal(0, encoded.ByteLength));
        Assert.Equal(companion.Reference, inspection.Images[0].Source!.Location!.AssetReference);
        Assert.Equal(original, inspection.Images[0].Source!.Original!.CopyContent());
        Assert.Equal(SceneValueProvenance.Unknown, preview.Units!.Provenance);
        Assert.Equal(SceneValueProvenance.Unknown, inspection.Units!.Provenance);
        Assert.All(source.Opened, reference => Assert.Equal(companion.Reference, reference));
        Assert.Equal(2, source.Opened.Count);
        Assert.True(previewInput.CanRead);
        Assert.False(source.Disposed);
        art.AsSpan().Clear();
        using var retained = Image.Load<Rgba32>(image.CopyContent());
        Assert.Equal(new Rgba32(91, 27, 201, 128), retained[1, 0]);
    }

    /// <summary>Preview uses only explicit Granny animation selection and retains the original matrix shear keys.</summary>
    [Fact]
    public async Task PreviewRetainsExplicitMatrixAnimationWithoutGuessingClips()
    {
        var last = Matrix4x4.Identity;
        last.M21 = .5f;
        var model = GrnModelBuilderTests.BoneModel([GrnModelBuilderTests.BonePayload(0)],
            GrnScaleShearAnimationTests.Source(1, Matrix4x4.Identity, last));
        var bytes = GrannyModelSourceFixture.Encode(model);
        await using var source = new GrannyModelSourceTestSource();
        var item = new ModelSourceItem(source, source.Add("actor.grn", bytes));
        using var restInput = new MemoryStream(bytes, writable: false);
        using var animatedInput = new MemoryStream(bytes, writable: false);
        await using var restCache = new AseModelReadCache();
        await using var animatedCache = new AseModelReadCache();
        var token = TestContext.Current.CancellationToken;
        var reader = new GrnModelSourceReader();
        var rest = reader.Read(item, new ModelReadContext(item, restInput, restCache,
            purpose: ModelReadPurpose.Preview), token).Document;
        var animated = reader.Read(item, new ModelReadContext(item, animatedInput, animatedCache,
            appOptions: new Dictionary<string, string> { [GrannyModelSourceOptions.OwnAnimationOption] = "true" },
            purpose: ModelReadPurpose.Preview), token).Document;

        Assert.Empty(rest.Animations);
        var matrices = Assert.Single(Assert.Single(animated.Animations).MatrixTracks).Matrices;
        Assert.Equal(2, matrices.Count);
        Assert.Equal(Matrix4x4.Identity, matrices[0]);
        Assert.Equal(last, matrices[1]);
        Assert.NotEmpty(animated.Skins);
        Assert.Equal(SceneValueProvenance.Unknown, animated.Units!.Provenance);
        Assert.Empty(source.Opened);
    }

    /// <summary>A caller's explicit scale remains an assumption and invalid scale is rejected for every read purpose.</summary>
    /// <param name="purpose">The read intent whose optional unit policy is being checked.</param>
    [Theory]
    [InlineData(ModelReadPurpose.Conversion)]
    [InlineData(ModelReadPurpose.Inspection)]
    [InlineData(ModelReadPurpose.Preview)]
    public async Task ExplicitUnitsRetainValidation(ModelReadPurpose purpose)
    {
        await using var source = new GrannyModelSourceTestSource();
        var item = new ModelSourceItem(source, source.Add("model.gr2", []));
        using var input = new MemoryStream();
        await using var cache = new AseModelReadCache();
        var units = AseModelUnits.Resolve(new ModelReadContext(item, input, cache,
            appOptions: new Dictionary<string, string> { [AseModelUnits.OptionName] = ".25" }, purpose: purpose));
        Assert.Equal(.25, units.MetersPerUnit);
        Assert.Equal(SceneValueProvenance.Assumed, units.Provenance);
        Assert.Throws<ArgumentException>(() => AseModelUnits.Resolve(new ModelReadContext(item, input, cache,
            appOptions: new Dictionary<string, string> { [AseModelUnits.OptionName] = "NaN" }, purpose: purpose)));
    }
}
