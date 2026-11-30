// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Formats.Granny;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Inspection;
using Slfx77.Multitool.Core.Models.Sources;
using Slfx77.Multitool.Media.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Exercises full original Granny 1 inspection through retained sources without entering pixel decoders.</summary>
public sealed class GrnModelInspectionTests
{
    /// <summary>Inspection preserves the conversion geometry, complete rig and exact source bytes without owning the caller's source.</summary>
    [Fact]
    public async Task UntexturedInspectionRetainsGeometryRigAndOriginalSource()
    {
        var bytes = GrannyModelSourceFixture.Encode(GrnModelBuilderTests.BoneModel([GrnModelBuilderTests.BonePayload(0)]));
        var original = (byte[])bytes.Clone();
        await using var source = new GrannyModelSourceTestSource();
        var item = new ModelSourceItem(source, source.Add("models/actor.bin", bytes, "entry-7"));
        using var inspectionInput = new MemoryStream(bytes, writable: false);
        using var conversionInput = new MemoryStream(bytes, writable: false);
        await using var inspectionCache = new AseModelReadCache();
        await using var conversionCache = new AseModelReadCache();
        var reader = new GrnModelSourceReader();
        var actual = reader.Read(item, new ModelReadContext(item, inspectionInput, inspectionCache,
            ModelNativeDetail.Full, purpose: ModelReadPurpose.Inspection), TestContext.Current.CancellationToken);
        var expected = reader.Read(item, new ModelReadContext(item, conversionInput, conversionCache,
            appOptions: new Dictionary<string, string> { [AseModelUnits.OptionName] = ".01" }),
            TestContext.Current.CancellationToken);

        var geometry = Assert.Single(Assert.Single(actual.Document.Meshes).Primitives);
        var converted = Assert.Single(Assert.Single(expected.Document.Meshes).Primitives);
        Assert.Equal(converted.Vertices, geometry.Vertices);
        Assert.Equal(converted.Indices, geometry.Indices);
        Assert.Equal(converted.SkinInfluences!.JointIndices, geometry.SkinInfluences!.JointIndices);
        Assert.Equal(converted.SkinInfluences.Weights, geometry.SkinInfluences.Weights);
        Assert.Equal(expected.Document.Skins[0].InverseBindMatrices, actual.Document.Skins[0].InverseBindMatrices);
        Assert.Equal(SceneValueProvenance.Unknown, actual.Document.Units!.Provenance);
        Assert.Equal(item.Reference, actual.Coverage.Source);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(original)), actual.Document.SourceProvenance!.Sha256);
        Assert.Equal(0, actual.Coverage.DroppedCount);
        Assert.All(actual.Document.Materials, material => Assert.Null(material.Source?.RequiredPreparation));
        Assert.True(inspectionInput.CanRead);
        Assert.False(source.Disposed);
        Assert.Empty(source.Opened);
        bytes.AsSpan().Clear();
        Assert.Equal(original, Assert.Single(actual.Document.NativeStates, state => state.Kind == "awt.granny.raw").CopyRawContent());
        Assert.NotEqual(Vector3.Zero, geometry.Vertices[1].Position);
    }

    /// <summary>Invalid encoded pixels in each supported header profile survive inspection instead of invoking the decoder or disappearing.</summary>
    /// <param name="encoding">The original raw/BIKi encoding selector.</param>
    [Theory]
    [InlineData(0u)]
    [InlineData(4u)]
    [InlineData(5u)]
    public async Task MalformedPixelBodiesRemainEncodedCandidates(uint encoding)
    {
        var bytes = MalformedTextureModel(encoding);
        await using var source = new GrannyModelSourceTestSource();
        var item = new ModelSourceItem(source, source.Add("model.grn", bytes, "entry-9"));
        using var input = new MemoryStream(bytes, writable: false);
        await using var cache = new AseModelReadCache();
        var result = new GrnModelSourceReader().Read(item, new ModelReadContext(item, input, cache,
            purpose: ModelReadPurpose.Inspection), TestContext.Current.CancellationToken);

        var image = Assert.Single(result.Document.Images);
        Assert.NotNull(image.Source?.Original);
        Assert.Equal(PixelRecord(encoding), image.Source!.Original!.CopyContent());
        Assert.Equal(0, image.ByteLength);
        Assert.Single(result.Document.Meshes);
        Assert.Single(result.Document.Skins);
        var material = Assert.Single(result.Document.Materials);
        Assert.NotNull(material.Source?.RequiredPreparation);
        Assert.Null(material.Texture);
        var failure = Assert.Throws<NotSupportedException>(() =>
            SceneValidation.RequirePreparedMaterials(result.Document, TestContext.Current.CancellationToken));
        Assert.Contains("awt.grn.material-preparation", failure.Message, StringComparison.Ordinal);
        Assert.True(input.CanRead);
    }

    /// <summary>Inspection applies only the explicitly selected animation, preserving complete scale/shear tracks.</summary>
    [Fact]
    public async Task InspectionRetainsExplicitMatrixAnimation()
    {
        var last = Matrix4x4.Identity;
        last.M21 = .5f;
        var model = GrnModelBuilderTests.BoneModel([GrnModelBuilderTests.BonePayload(0)],
            GrnScaleShearAnimationTests.Source(1, Matrix4x4.Identity, last));
        var bytes = GrannyModelSourceFixture.Encode(model);
        await using var source = new GrannyModelSourceTestSource();
        var item = new ModelSourceItem(source, source.Add("actor.grn", bytes));
        using var input = new MemoryStream(bytes, writable: false);
        await using var cache = new AseModelReadCache();
        var options = new Dictionary<string, string> { [GrannyModelSourceOptions.OwnAnimationOption] = "true" };
        var result = new GrnModelSourceReader().Read(item, new ModelReadContext(item, input, cache,
            appOptions: options, purpose: ModelReadPurpose.Inspection), TestContext.Current.CancellationToken);

        var track = Assert.Single(Assert.Single(result.Document.Animations).MatrixTracks);
        Assert.Equal(new[] { Matrix4x4.Identity, last }, track.Matrices);
        Assert.NotEmpty(result.Document.Meshes);
        Assert.Empty(source.Opened);
    }

    /// <summary>The shared inspection operation completes and reports unresolved source work, including when no writer is selected.</summary>
    /// <param name="requestWriter">Whether to ask GLB for a plan and verify its explicit rejection independently of inspection success.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SharedInspectionReportsPreparationWithoutDecoding(bool requestWriter)
    {
        var bytes = MalformedTextureModel(4);
        await using var source = new GrannyModelSourceTestSource();
        var item = new ModelSourceItem(source, source.Add("model.grn", bytes, "selected"));
        var input = ModelInputItem.File(item, Path.Combine(Path.GetTempPath(), "inspection-model.grn"));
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
        Assert.Equal("awt.grn.material-preparation",
            Assert.Single(result.Document.MaterialPreparationRequirements).Requirement.Code);
        Assert.Null(result.CleanupFailure);
        Assert.Null(result.UnretiredInput);
        Assert.Null(result.UnretiredCache);
        Assert.False(source.Disposed);
        if (requestWriter)
        {
            Assert.Contains("awt.grn.material-preparation", Assert.Single(result.Writers).Failure!, StringComparison.Ordinal);
            Assert.Equal(1, result.ExitCode);
        }
        else
        {
            Assert.Empty(result.Writers);
            Assert.Equal(0, result.ExitCode);
        }
    }

    /// <summary>Reuses the real-layout textured fixture while replacing only its original encoded pixel record.</summary>
    /// <param name="encoding">The encoding stored verbatim in the header.</param>
    /// <returns>A complete original file with valid geometry and an intentionally truncated image body.</returns>
    private static byte[] MalformedTextureModel(uint encoding)
    {
        var original = GrnModelAppearanceBuilderTests.TexturedModel(true);
        var model = new GrannyFile
        {
            Name = original.Name,
            Sections = [new GrannySection
        {
            Tag = GrannyFile.BodySectionTag,
            Records = original.Body!.Records.Select(record => record.Code == 0x0303
                ? new GrannyRecord { Tag = record.Tag, DescendantCount = record.DescendantCount, Payload = PixelRecord(encoding) }
                : record).ToArray()
        }]
        };
        return GrannyModelSourceFixture.Encode(model);
    }

    /// <summary>Writes declared dimensions and encoding while supplying too few bytes for raw RGBA or BIKi decoding.</summary>
    /// <param name="encoding">The header's original encoding selector.</param>
    /// <returns>Owned header and malformed pixel bytes, never a PNG substitute.</returns>
    private static byte[] PixelRecord(uint encoding)
    {
        var bytes = new byte[13];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, 2);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), encoding);
        bytes[12] = 0xfe;
        return bytes;
    }
}
