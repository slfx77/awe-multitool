// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Canvas;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Compares direct OMT appearance with independent legacy parsing and checks retained source ownership.</summary>
public sealed class OmtModelAppearanceBuilderTests
{
    private const string SourceIdentity = "fixture:source-generation-17/container-occurrence-3";
    private static readonly int[] Triangle = [0, 1, 2];

    /// <summary>Direct preparation preserves geometry, alpha, UV wrapping and decoded pixels without an interchange round trip.</summary>
    /// <param name="textured">Whether the referenced canvas remains in the container.</param>
    /// <param name="transparency">The material's stored transparency, independent of color-key alpha.</param>
    /// <param name="alphaMode">The independently expected presentation alpha policy.</param>
    [Theory]
    [InlineData(true, 0f, SceneAlphaMode.Mask)]
    [InlineData(true, .4f, SceneAlphaMode.Blend)]
    [InlineData(false, 0f, SceneAlphaMode.Opaque)]
    public void DirectSceneMatchesParsedLegacyAppearance(bool textured, float transparency, SceneAlphaMode alphaMode)
    {
        using var fixture = new OmtThumbnailFixture();
        var bytes = OmtNativePreviewAdmissionTests.Container(textured ? fixture.Payload : []);
        var material = OmtFile.GetFileList(bytes).Single(entry => entry.Directory == OmtFile.MaterialType);
        BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(checked((int)material.Offset + 4)), transparency);
        using var source = Open(fixture, bytes);
        var actual = Build(source);
        AssertAppearance(Legacy(bytes), actual);
        Assert.Equal(SourceIdentity, actual.SourceIdentity);
        Assert.Equal("OMT", actual.SourceFormat);
        Assert.Equal(SceneHandedness.RightHanded, actual.SourceBasis!.Handedness);
        Assert.True(actual.SourceBasis.NormalizedByReader);
        Assert.Equal(Vector3.UnitY, actual.SourceBasis.Up);
        Assert.Equal(SceneValueProvenance.Unknown, actual.Units!.Provenance);
        Assert.Equal(source.Entries.Where(entry => entry.Directory == OmtFile.ShapeType).Select(entry => entry.Name),
            actual.Nodes.Select(node => node.Name));
        Assert.Equal(Enumerable.Range(0, 4), actual.Scenes[0].RootNodeIndices);
        Assert.Null(actual.Nodes[2].MeshIndex);
        Assert.Null(actual.Nodes[3].MeshIndex);
        var primitive = Assert.Single(actual.Meshes[0].Primitives);
        Assert.Equal(Triangle, primitive.Indices);
        Assert.Equal(new Vector3(1, 2, -6), primitive.Vertices[0].Position);
        Assert.Equal(Vector3.UnitZ, primitive.Vertices[0].Normal);
        Assert.Equal(Vector2.Zero, primitive.Vertices[0].TexCoord);
        Assert.Equal(new Vector2(2, 0), primitive.Vertices[1].TexCoord);
        Assert.Equal(new Vector2(0, 1), primitive.Vertices[2].TexCoord);
        var surface = Assert.Single(actual.Materials);
        Assert.Equal(alphaMode, surface.AlphaMode);
        Assert.Null(surface.Source);
        Assert.Null(surface.RenderState);
        if (textured)
        {
            Assert.Equal(SceneTextureWrap.Repeat, Assert.Single(actual.Samplers).WrapU);
            using var pixels = SixLabors.ImageSharp.Image.Load<Rgba32>(Assert.Single(actual.Images).CopyContent());
            Assert.Equal(3, pixels.Width);
            Assert.Equal(2, pixels.Height);
            Assert.Equal(new Rgba32(255, 0, 255, 0), pixels[0, 0]);
            Assert.Equal(new Rgba32(0x11, 0x22, 0x33, 255), pixels[1, 0]);
        }
        else Assert.Equal(new Vector4(1, 0, 0, 1), surface.BaseColor);
        Assert.Equal(bytes, File.ReadAllBytes(source.Path));
    }

    /// <summary>Collision opt-in covers both absent and deleted material links with the same explicit neutral surface.</summary>
    /// <param name="includeCollision">Whether unresolved-material shapes should have visible primitives.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CollisionSelectionKeepsOriginalNodeOrder(bool includeCollision)
    {
        using var fixture = new OmtThumbnailFixture();
        var bytes = OmtNativePreviewAdmissionTests.Container(fixture.Payload);
        using var source = Open(fixture, bytes);
        var actual = Build(source, includeCollision);
        AssertAppearance(Legacy(bytes, includeCollision), actual);
        Assert.Equal(4, actual.Nodes.Count);
        for (var node = 0; node < actual.Nodes.Count; node++)
        {
            var metadata = ShapeMetadata(actual, node);
            Assert.Equal(node, metadata["directoryOrdinal"]!.GetValue<int>());
            Assert.Equal(source.Entries[node].Id, metadata["chunkId"]!.GetValue<int>());
        }
        if (!includeCollision) return;
        Assert.Equal(2, actual.Materials.Count);
        var fallback = actual.Materials[1];
        Assert.True(fallback.Unlit);
        Assert.True(fallback.DoubleSided);
        Assert.Equal(Vector4.One, fallback.BaseColor);
        Assert.Null(fallback.Texture);
        Assert.Equal(1, Assert.Single(actual.Meshes[2].Primitives).MaterialIndex);
        Assert.Equal(1, Assert.Single(actual.Meshes[3].Primitives).MaterialIndex);
    }

    /// <summary>Even identical chunk IDs and labels select their own geometry and retain the original all-entry ordinal.</summary>
    [Fact]
    public void SelectedDuplicateOccurrenceRetainsExactGeometryAndIdentity()
    {
        using var fixture = new OmtThumbnailFixture();
        var bytes = DuplicateOccurrence(fixture.Payload);
        using var source = Open(fixture, bytes);
        Assert.Equal(source.Entries[0].Name, source.Entries[1].Name);
        Assert.Equal(source.Entries[0].Id, source.Entries[1].Id);
        for (var ordinal = 0; ordinal < 2; ordinal++)
        {
            var entry = source.Entries[ordinal];
            var actual = OmtModelAppearanceBuilder.BuildShape(source, entry, "selected",
                sourceIdentity: SourceIdentity, cancellationToken: TestContext.Current.CancellationToken);
            var legacyEntry = OmtFile.GetFileList(bytes)[ordinal];
            var legacy = OmSceneBuilder.BuildShape(bytes, legacyEntry, "selected", sourceIdentity: SourceIdentity);
            AssertAppearance(Adapt(legacy), actual);
            Assert.Single(actual.Nodes);
            Assert.Equal(new Vector3(ordinal == 0 ? 1 : 9, 2, -6), actual.Meshes[0].Primitives[0].Vertices[0].Position);
            var metadata = ShapeMetadata(actual, 0);
            Assert.Equal(SourceIdentity, metadata["sourceIdentity"]!.GetValue<string>());
            Assert.Equal(ordinal, metadata["directoryOrdinal"]!.GetValue<int>());
            Assert.Equal(entry.Offset, metadata["entryOffset"]!.GetValue<long>());
            Assert.Equal(entry.Size, metadata["entryLength"]!.GetValue<long>());
        }
        Assert.Equal(bytes, File.ReadAllBytes(source.Path));
    }

    /// <summary>Production preview and thumbnail requests retain exact occurrences while the omitted ordinal keeps first-ID behavior.</summary>
    /// <param name="thumbnail">Whether preparation also records the gallery's exact consumed-source fingerprint.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProductionPreparationSelectsExactOccurrences(bool thumbnail)
    {
        using var fixture = new OmtThumbnailFixture();
        var bytes = DuplicateOccurrence(fixture.Payload);
        var path = Path.Combine(fixture.Root, "appearance.omt");
        File.WriteAllBytes(path, bytes);
        var request = new ModelPreviewRequest(ModelSource.Shape, path, "same display label", ChunkId: 1);
        var first = PrepareRequest(request with { OmtDirectoryOrdinal = 0 }, fixture.Root, thumbnail);
        var second = PrepareRequest(request with { OmtDirectoryOrdinal = 1 }, fixture.Root, thumbnail);
        var historical = PrepareRequest(request, fixture.Root, thumbnail);
        var repeated = PrepareRequest(request with { OmtDirectoryOrdinal = 1 }, fixture.Root, thumbnail);
        Assert.NotEqual(first.Model.SharedScene!.SourceIdentity, second.Model.SharedScene!.SourceIdentity);
        Assert.Equal(first.Model.SharedScene.SourceIdentity, historical.Model.SharedScene!.SourceIdentity);
        Assert.Equal(second.Model.SharedScene.SourceIdentity, repeated.Model.SharedScene!.SourceIdentity);
        Assert.Equal(0, ShapeMetadata(first.Model.SharedScene, 0)["directoryOrdinal"]!.GetValue<int>());
        Assert.Equal(1, ShapeMetadata(second.Model.SharedScene, 0)["directoryOrdinal"]!.GetValue<int>());
        Assert.Equal(0, ShapeMetadata(historical.Model.SharedScene, 0)["directoryOrdinal"]!.GetValue<int>());
        Assert.Equal(1f, first.Model.SharedScene.Meshes[0].Primitives[0].Vertices[0].Position.X);
        Assert.Equal(9f, second.Model.SharedScene.Meshes[0].Primitives[0].Vertices[0].Position.X);
        AssertAppearance(first.Model.SharedScene, historical.Model.SharedScene);
        AssertAppearance(second.Model.SharedScene, repeated.Model.SharedScene);
        if (thumbnail)
        {
            Assert.Equal(32, first.Hash!.Length);
            Assert.Equal(32, second.Hash!.Length);
            Assert.NotEqual(first.Hash, second.Hash);
            Assert.Equal(first.Hash, historical.Hash);
            Assert.Equal(second.Hash, repeated.Hash);
        }
        // Another shape ID, a non-shape entry and an out-of-range position must never select a substitute.
        foreach (var stale in new[] { 2, 4, 999 })
            Assert.Throws<InvalidDataException>(() => PrepareRequest(request with { OmtDirectoryOrdinal = stale },
                fixture.Root, thumbnail));
        Assert.Equal(bytes, File.ReadAllBytes(path));
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.CanWrite);
    }

    /// <summary>The registered prepared-model export retains native geometry, texture pixels and included collision materials after source retirement.</summary>
    [Fact]
    public async Task RegisteredExportRetainsPreparedAppearanceAfterSourceRetirement()
    {
        using var fixture = new OmtThumbnailFixture();
        using var source = Open(fixture, OmtNativePreviewAdmissionTests.Container(fixture.Payload));
        var token = TestContext.Current.CancellationToken;
        var scene = Build(source, includeCollision: true);
        var prepared = ModelPreviewPreparation.FromScene(scene, 1, token);
        await source.DisposeAsync();
        // Holding an exclusive source handle proves the deferred exporter cannot reopen any input leaf.
        using var exclusive = File.Open(source.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var result = await AweOperations.ExportModelAsync(new ModelExportRequest(prepared, fixture.Root, "prepared"), token);
        Assert.Equal(4, result.Triangles);
        var glb = SharpGLTF.Schema2.ModelRoot.Load(result.OutputPath!);
        Assert.Equal(4, glb.LogicalMeshes.Count);
        var surface = glb.LogicalMeshes[0].Primitives[0];
        Assert.Equal(new Vector3(1, 2, -6), surface.GetVertexAccessor("POSITION").AsVector3Array()[0]);
        Assert.Equal(Vector3.UnitZ, surface.GetVertexAccessor("NORMAL").AsVector3Array()[0]);
        Assert.Equal(Vector2.Zero, surface.GetVertexAccessor("TEXCOORD_0").AsVector2Array()[0]);
        Assert.Equal(SharpGLTF.Schema2.AlphaMode.MASK, surface.Material.Alpha);
        var collision = glb.LogicalMeshes[2].Primitives[0].Material;
        Assert.Same(collision, glb.LogicalMeshes[3].Primitives[0].Material);
        Assert.True(collision.DoubleSided);
        Assert.True(collision.Unlit);
        Assert.Equal(Vector4.One, collision.FindChannel("BaseColor")!.Value.Color);
        using var pixels = SixLabors.ImageSharp.Image.Load<Rgba32>(Assert.Single(glb.LogicalImages).Content.Content.Span);
        Assert.Equal(new Rgba32(255, 0, 255, 0), pixels[0, 0]);
        Assert.Equal(new Rgba32(0x11, 0x22, 0x33, 255), pixels[1, 0]);
        Assert.Same(scene, prepared.SharedScene);
        Assert.Null(prepared.Document);
        Assert.Equal(new Vector3(1, 2, -6), scene.Meshes[0].Primitives[0].Vertices[0].Position);
    }

    /// <summary>Fallback normals preserve authored polygon directions while retained original point and NaN bits stay independent.</summary>
    [Fact]
    public void NormalFallbackRetainsOriginalParsedState()
    {
        using var fixture = new OmtThumbnailFixture();
        var bytes = OmtNativePreviewAdmissionTests.Container([], new Vector3(float.NaN), new Vector3(0, -3, 0));
        using var source = Open(fixture, bytes);
        var actual = Build(source);
        AssertAppearance(Legacy(bytes), actual);
        var primitive = actual.Meshes[0].Primitives[0];
        Assert.Equal(-Vector3.UnitY, primitive.Vertices[1].Normal);
        var fallback = JsonNode.Parse(primitive.ExtrasJson!)!["aweOmtNormalFallback"]!;
        Assert.Equal("authored-polygon-normal-for-nonfinite-corner", fallback["policy"]!.GetValue<string>());
        Assert.Equal(1, Assert.Single(fallback["vertexIndices"]!.AsArray())!.GetValue<int>());
        var retained = ShapeState(actual, 0);
        var packet = retained.CopyRawContent();
        Assert.Equal(6f, BinaryPrimitives.ReadSingleLittleEndian(packet.AsSpan(44)));
        Assert.True(float.IsNaN(BinaryPrimitives.ReadSingleLittleEndian(packet.AsSpan(84))));
        packet[44] ^= 0xff;
        Assert.Equal(6f, BinaryPrimitives.ReadSingleLittleEndian(retained.CopyRawContent().AsSpan(44)));
        Assert.Equal(bytes, File.ReadAllBytes(source.Path));
    }

    /// <summary>Matching paths and entry values cannot authorize an occurrence from another directory snapshot.</summary>
    [Fact]
    public void ForeignSelectionIsRejectedWithoutRetiringTheCallerSource()
    {
        using var fixture = new OmtThumbnailFixture();
        using var source = Open(fixture, OmtNativePreviewAdmissionTests.Container(fixture.Payload));
        using var peer = OmSceneSource.Open(source.Path, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Throws<ArgumentException>(() => OmtModelAppearanceBuilder.BuildShape(source, peer.Entries[0], "foreign",
            cancellationToken: TestContext.Current.CancellationToken));
        var entry = source.Entries[0];
        var copied = new ArchiveEntry
        {
            Name = entry.Name,
            Directory = entry.Directory,
            Id = entry.Id,
            Offset = entry.Offset,
            Size = entry.Size
        };
        Assert.Throws<ArgumentException>(() => OmtModelAppearanceBuilder.BuildShape(source, copied, "copied",
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.Single(OmtModelAppearanceBuilder.BuildShape(source, entry, "valid",
            cancellationToken: TestContext.Current.CancellationToken).Meshes);
        using var cursor = source.OpenRead(entry, TestContext.Current.CancellationToken);
        Assert.True(cursor.CanRead);
    }

    /// <summary>Both request and source retirement cancellation reject new preparation without transferring ownership.</summary>
    /// <param name="cancelSource">Whether the canceled token belongs to the source instead of this request.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CancellationAppliesToSceneAndShape(bool cancelSource)
    {
        using var fixture = new OmtThumbnailFixture();
        using var cancellation = new CancellationTokenSource();
        using var source = Open(fixture, OmtNativePreviewAdmissionTests.Container(fixture.Payload),
            cancelSource ? cancellation.Token : TestContext.Current.CancellationToken);
        cancellation.Cancel();
        var request = cancelSource ? TestContext.Current.CancellationToken : cancellation.Token;
        Assert.ThrowsAny<OperationCanceledException>(() => OmtModelAppearanceBuilder.BuildScene(source, "canceled",
            cancellationToken: request));
        Assert.ThrowsAny<OperationCanceledException>(() => OmtModelAppearanceBuilder.BuildShape(source, source.Entries[0],
            "canceled", cancellationToken: request));
        if (!cancelSource) Assert.Equal(2, Build(source).Meshes.Count);
    }

    /// <summary>Preparation closes all admitted cursors and its fully owned result remains usable after source retirement.</summary>
    [Fact]
    public async Task PreparedSceneOutlivesSourceWithoutOutstandingReads()
    {
        using var fixture = new OmtThumbnailFixture();
        using var source = Open(fixture, OmtNativePreviewAdmissionTests.Container(fixture.Payload));
        var actual = Build(source);
        var retirement = source.DisposeAsync();
        Assert.True(retirement.IsCompletedSuccessfully, "Preparation retained an input cursor after returning its document.");
        await retirement;
        SceneValidation.Validate(actual, TestContext.Current.CancellationToken);
        Assert.Equal(new Vector3(1, 2, -6), actual.Meshes[0].Primitives[0].Vertices[0].Position);
        using var pixels = SixLabors.ImageSharp.Image.Load<Rgba32>(Assert.Single(actual.Images).CopyContent());
        Assert.Equal(new Rgba32(0x11, 0x22, 0x33, 255), pixels[1, 0]);
        Assert.Throws<ObjectDisposedException>(() => Build(source));
    }

    /// <summary>Compares drawn appearance without requiring the legacy path to retain newly preserved hidden nodes.</summary>
    private static void AssertAppearance(ModelDocument expected, ModelDocument actual)
    {
        SceneValidation.Validate(actual, TestContext.Current.CancellationToken);
        Assert.Equal(expected.Meshes.Count, actual.Meshes.Count);
        for (var mesh = 0; mesh < expected.Meshes.Count; mesh++)
        {
            Assert.Equal(expected.Meshes[mesh].Primitives.Count, actual.Meshes[mesh].Primitives.Count);
            for (var index = 0; index < expected.Meshes[mesh].Primitives.Count; index++)
            {
                var left = expected.Meshes[mesh].Primitives[index];
                var right = actual.Meshes[mesh].Primitives[index];
                Assert.Equal(left.Vertices, right.Vertices);
                Assert.Equal(left.Indices, right.Indices);
                Assert.Equal(left.MaterialIndex, right.MaterialIndex);
                Assert.Equal(left.ExtrasJson, right.ExtrasJson);
            }
        }
        Assert.Equal(expected.Materials.Count, actual.Materials.Count);
        for (var index = 0; index < expected.Materials.Count; index++)
        {
            var left = expected.Materials[index];
            var right = actual.Materials[index];
            Assert.Equal(left.BaseColor, right.BaseColor);
            Assert.Equal(left.AlphaMode, right.AlphaMode);
            Assert.Equal(left.AlphaCutoff, right.AlphaCutoff);
            Assert.Equal(left.DoubleSided, right.DoubleSided);
            Assert.Equal(left.Unlit, right.Unlit);
            Assert.Equal(left.Texture, right.Texture);
        }
        Assert.Equal(expected.Samplers, actual.Samplers);
        Assert.Equal(expected.Images.Count, actual.Images.Count);
        for (var index = 0; index < expected.Images.Count; index++)
            Assert.Equal(expected.Images[index].CopyContent(), actual.Images[index].CopyContent());
    }

    /// <summary>Adapts independently parsed legacy bytes for comparison with direct retained-source preparation.</summary>
    private static ModelDocument Legacy(byte[] bytes, bool includeCollision = false) =>
        Adapt(OmSceneBuilder.BuildScene(bytes, "scene", includeCollision, SourceIdentity));

    /// <summary>Uses the existing production native-admission adapter only for the expected comparison document.</summary>
    private static ModelDocument Adapt(LegacyModelDocument document)
    {
        Assert.True(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        return scene!;
    }

    /// <summary>Builds an ordinary prepared scene using the active test's cancellation and stable container identity.</summary>
    private static ModelDocument Build(OmSceneSource source, bool includeCollision = false) =>
        OmtModelAppearanceBuilder.BuildScene(source, "scene", includeCollision, SourceIdentity,
            TestContext.Current.CancellationToken);

    /// <summary>Exercises the actual preview or thumbnail entry point and requires direct Shared scene ownership.</summary>
    private static (ModelPreviewPreparation Model, byte[]? Hash) PrepareRequest(ModelPreviewRequest request,
        string root, bool thumbnail)
    {
        var token = TestContext.Current.CancellationToken;
        var result = thumbnail ? ModelPreviewBuilder.PrepareThumbnail(request, root, token) :
            new ModelThumbnailPreparation(ModelPreviewBuilder.Prepare(request, cancellationToken: token), null);
        Assert.NotNull(result.Model.SharedScene);
        Assert.Null(result.Model.Document);
        Assert.True(result.Model.HasContent);
        Assert.True(result.Model.SourceGlbSha256.IsEmpty);
        Assert.Equal(1, result.Model.Triangles);
        return (result.Model, result.ContentHash);
    }

    /// <summary>Gives the second original shape the same ID and label but independent geometry, without rewriting its directory order.</summary>
    private static byte[] DuplicateOccurrence(byte[] canvas)
    {
        var bytes = OmtNativePreviewAdmissionTests.Container(canvas);
        var original = OmtFile.ReadStrict(bytes, TestContext.Current.CancellationToken).SourceEntries[1];
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(original.RecordOffset), 1);
        // 3DSP header, revision, legacy header and point count precede the first X coordinate.
        BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(original.Offset + 50), 9f);
        return bytes;
    }

    /// <summary>Writes only this test's tiny container and returns the caller-owned retained source.</summary>
    private static OmSceneSource Open(OmtThumbnailFixture fixture, byte[] bytes, CancellationToken? cancellationToken = null)
    {
        var path = Path.Combine(fixture.Root, "appearance.omt");
        File.WriteAllBytes(path, bytes);
        return OmSceneSource.Open(path, cancellationToken: cancellationToken ?? TestContext.Current.CancellationToken);
    }

    /// <summary>Finds the exact retained parsed shape for an original selection node.</summary>
    private static SceneNativeState ShapeState(ModelDocument document, int node) =>
        Assert.Single(document.NativeStates, state => state.Kind == "awt.omt.appearance-shape" &&
            state.Target.Kind == SceneElementKind.Node && state.Target.Index == node);

    /// <summary>Reads occurrence metadata separately from the ordinary rendered appearance.</summary>
    private static JsonNode ShapeMetadata(ModelDocument document, int node) => JsonNode.Parse(ShapeState(document, node).PayloadJson)!;
}
