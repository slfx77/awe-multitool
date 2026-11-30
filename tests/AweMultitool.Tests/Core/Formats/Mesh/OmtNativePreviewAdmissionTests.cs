using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Tests.Core.Formats.Canvas;
using SharpGLTF.Schema2;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Exercises real OMT directory, shape, material and canvas parsing before native admission.</summary>
public sealed class OmtNativePreviewAdmissionTests
{
    private static readonly string[] ExpectedNodeNames = ["repeated_1", "repeated_2"];
    private static readonly int[] ExpectedRoots = [0, 1];
    private static readonly int[] ExpectedTriangle = [0, 1, 2];

    /// <summary>Duplicate names keep distinct roots while coordinates, winding, UVs and shared texture identity survive adaptation.</summary>
    [Fact]
    public void ParsedShapesPreserveGeometryTextureAndSourceIdentity()
    {
        using var artwork = new OmtThumbnailFixture();
        var bytes = Container(artwork.Payload);
        var document = OmSceneBuilder.BuildScene(bytes, "scene", sourceIdentity: "source:17/container");
        Assert.Equal(ModelSourceKind.Omt, document.SourceKind);
        Assert.True(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        Assert.Equal("OMT", scene.SourceFormat);
        Assert.Equal("source:17/container", scene.SourceIdentity);
        Assert.Equal(ExpectedNodeNames, scene.Nodes.Select(static node => node.Name));
        Assert.Equal(ExpectedRoots, scene.Scenes[0].RootNodeIndices);
        Assert.NotEqual(scene.Nodes[0].MeshIndex, scene.Nodes[1].MeshIndex);
        var primitive = Assert.Single(scene.Meshes[0].Primitives);
        Assert.Equal(ExpectedTriangle, primitive.Indices);
        Assert.Equal(new Vector3(1, 2, -6), primitive.Vertices[0].Position);
        Assert.Equal(new Vector3(3, 2, -6), primitive.Vertices[1].Position);
        Assert.Equal(Vector3.UnitZ, primitive.Vertices[0].Normal);
        Assert.Equal(Vector2.Zero, primitive.Vertices[0].TexCoord);
        Assert.Equal(new Vector2(2, 0), primitive.Vertices[1].TexCoord);
        Assert.Equal(new Vector2(0, 1), primitive.Vertices[2].TexCoord);
        var material = Assert.Single(scene.Materials);
        Assert.True(material.Unlit);
        Assert.False(material.DoubleSided);
        Assert.Equal(SceneAlphaMode.Mask, material.AlphaMode);
        Assert.Equal(0, material.Texture!.Value.ImageIndex);
        Assert.Equal(SceneTextureWrap.Repeat, Assert.Single(scene.Samplers).WrapU);
        Assert.Equal(42, Assert.Single(document.Textures).SourceChunkId);
        Assert.Equal(document.Textures[0].PngBytes, Assert.Single(scene.Images).CopyContent());

        var selected = OmtFile.GetFileList(bytes).Single(static entry => entry.Directory == OmtFile.ShapeType && entry.Id == 2);
        var shape = OmSceneBuilder.BuildShape(bytes, selected, "same display", sourceIdentity: "source:17/shape:2");
        Assert.True(NativeModelPreviewAdmission.TryAdapt(shape, out var single, out reason,
            TestContext.Current.CancellationToken), reason);
        Assert.Equal("source:17/shape:2", single.SourceIdentity);
        Assert.Equal("repeated_2", Assert.Single(single.Nodes).Name);
    }

    /// <summary>Authored polygon directions repair only nonfinite corners while source bytes and valid per-corner directions remain intact.</summary>
    [Fact]
    public void NonfiniteCornerNormalsRetainAuthoredPolygonDirectionAndProvenance()
    {
        var bytes = Container([], new Vector3(float.NaN), new Vector3(0, -3, 0));
        var source = (byte[])bytes.Clone();
        var entry = OmtFile.GetFileList(bytes).First(static entry => entry.Directory == OmtFile.ShapeType);
        var parsed = OmShapeFile.Parse(bytes.AsSpan((int)entry.Offset, (int)entry.Size), entry.Name);
        Assert.True(float.IsNaN(parsed.Normals[1].X));
        Assert.Equal(new Vector3(0, -3, 0), parsed.Polygons[0].Normal);
        var document = OmSceneBuilder.BuildScene(bytes, "corner normals", sourceIdentity: "fixture:normal-fallback");
        Assert.Equal(source, bytes);
        var primitive = Assert.Single(document.Meshes[0].Primitives);
        Assert.Equal(Vector3.UnitZ, primitive.Vertices[0].Normal);
        Assert.Equal(-Vector3.UnitY, primitive.Vertices[1].Normal);
        Assert.Equal(Vector3.UnitZ, primitive.Vertices[2].Normal);
        Assert.Equal(ExpectedTriangle, primitive.Indices);
        Assert.Equal(new Vector3(3, 2, -6), primitive.Vertices[1].Position);
        Assert.Equal(new Vector2(2, 0), primitive.Vertices[1].TexCoord);
        Assert.True(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        var converted = Assert.Single(scene.Meshes[0].Primitives);
        Assert.Equal(primitive.ExtrasJson, converted.ExtrasJson);
        Assert.Equal(-Vector3.UnitY, converted.Vertices[1].Normal);
        var provenance = JsonNode.Parse(converted.ExtrasJson!)!["aweOmtNormalFallback"]!;
        Assert.Equal("authored-polygon-normal-for-nonfinite-corner", provenance["policy"]!.GetValue<string>());
        Assert.Equal(1, Assert.Single(provenance["vertexIndices"]!.AsArray())!.GetValue<int>());
        Assert.True(float.IsNaN(parsed.Normals[1].X));
    }

    /// <summary>An unavailable corner with no finite nonzero polygon direction stays explicit and cannot publish invalid native geometry.</summary>
    /// <param name="polygonUnavailable">Whether the polygon normal is nonfinite rather than zero.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UnrecoverableNormalsRequireExplicitNativeFallback(bool polygonUnavailable)
    {
        var polygonNormal = polygonUnavailable ? new Vector3(float.NaN) : Vector3.Zero;
        var document = OmSceneBuilder.BuildScene(Container([], new Vector3(float.NaN), polygonNormal), "unavailable normals");
        var primitive = Assert.Single(document.Meshes[0].Primitives);
        Assert.True(float.IsNaN(primitive.Vertices[1].Normal.X));
        Assert.Null(primitive.ExtrasJson);
        Assert.False(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason,
            TestContext.Current.CancellationToken));
        Assert.Null(scene);
        Assert.Contains("repeated_1", reason);
        Assert.Contains("vertex 1", reason);
        Assert.Contains("nonfinite normal", reason);
    }

    /// <summary>Both null and deleted material links remain hidden unless collision geometry is explicitly requested.</summary>
    [Fact]
    public void CollisionOptInUsesOneExplicitUnlitFallback()
    {
        using var artwork = new OmtThumbnailFixture();
        var bytes = Container(artwork.Payload);
        Assert.Equal(2, OmSceneBuilder.BuildScene(bytes, "visible").Meshes.Count);
        var document = OmSceneBuilder.BuildScene(bytes, "collision", includeCollision: true);
        Assert.Equal(4, document.Meshes.Count);
        Assert.True(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        Assert.Equal(2, scene.Materials.Count);
        var fallback = scene.Materials[1];
        Assert.True(fallback.Unlit);
        Assert.True(fallback.DoubleSided);
        Assert.Equal(Vector4.One, fallback.BaseColor);
        Assert.Null(fallback.Texture);
        Assert.Equal(1, Assert.Single(scene.Meshes[2].Primitives).MaterialIndex);
        Assert.Equal(1, Assert.Single(scene.Meshes[3].Primitives).MaterialIndex);
    }

    /// <summary>A removed canvas keeps the builder's untextured diffuse tint instead of inventing a texture or dropping geometry.</summary>
    [Fact]
    public void MissingCanvasPreservesExistingUntexturedMaterialPolicy()
    {
        var document = OmSceneBuilder.BuildScene(Container([]), "missing canvas");
        Assert.True(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        Assert.Empty(scene.Images);
        var material = Assert.Single(scene.Materials);
        Assert.Null(material.Texture);
        Assert.Equal(new Vector4(1, 0, 0, 1), material.BaseColor);
        Assert.Equal(SceneAlphaMode.Opaque, material.AlphaMode);
    }

    /// <summary>Only the builder's explicit minus-one sentinel is accepted; malformed references are not converted to collision materials.</summary>
    /// <param name="materialIndex">An invalid normalized material index distinct from the collision sentinel.</param>
    [Theory]
    [InlineData(-2)]
    [InlineData(1)]
    public void OtherInvalidMaterialReferencesAreRejected(int materialIndex)
    {
        var document = OmSceneBuilder.BuildScene(Container([]), "invalid");
        var original = document.Meshes[0].Primitives[0];
        document.Meshes[0].Primitives[0] = new ModelPrimitive
        {
            Name = original.Name,
            Vertices = original.Vertices,
            Indices = original.Indices,
            MaterialIndex = materialIndex
        };
        Assert.False(NativeModelPreviewAdmission.TryAdapt(document, out _, out var reason,
            TestContext.Current.CancellationToken));
        Assert.NotNull(reason);
        Assert.False(ModelNeutralSceneAdapter.TryAdapt(document, out _, out reason, TestContext.Current.CancellationToken));
        Assert.NotNull(reason);
    }

    /// <summary>The real OMT builder and class effect policy retain source alpha and art natively while legacy viewer/export conventions remain distinct.</summary>
    /// <param name="className">An actual game class whose constructor applies additive blending.</param>
    /// <param name="strength">The independent expected source-alpha factor.</param>
    [Theory]
    [InlineData("C3DTractorBeam", 0.5f)]
    [InlineData("C3DHydrant", 0.3f)]
    [InlineData("C3DLightCone", 0.5f)]
    public void AdditiveEffectsRetainNativeArtAndExistingExportPolicy(string className, float strength)
    {
        using var artwork = new OmtThumbnailFixture();
        var document = OmSceneBuilder.BuildScene(Container(artwork.Payload), "effect", sourceIdentity: "fixture:additive");
        Assert.Equal(strength, AdditiveEffects.StrengthFor(className));
        AdditiveEffects.Apply(document.Materials, strength);
        var sourceImage = Assert.Single(document.Textures).PngBytes;
        var originalImage = (byte[])sourceImage.Clone();
        Assert.True(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        var material = Assert.Single(scene.Materials);
        Assert.Equal(SceneAlphaMode.Additive, material.AlphaMode);
        Assert.Equal(new Vector4(1, 1, 1, strength), material.BaseColor);
        Assert.True(material.Unlit);
        Assert.Equal(sourceImage, Assert.Single(scene.Images).CopyContent());
        Assert.Equal(SceneTextureWrap.Repeat, Assert.Single(scene.Samplers).WrapU);
        Assert.Equal(2, scene.Nodes.Count);
        Assert.False(ModelNeutralSceneAdapter.TryAdapt(document, out _, out reason,
            TestContext.Current.CancellationToken));
        Assert.Contains("Additive", reason);

        var (viewerBytes, viewerTriangles) = GltfModelExporter.BuildGlbBytes(document);
        Assert.Equal(2, viewerTriangles);
        var viewer = ModelRoot.ParseGLB(viewerBytes!);
        Assert.Equal("add", Assert.Single(viewer.LogicalMaterials).Extras!["blend"]!.GetValue<string>());
        Assert.Equal(originalImage, Assert.Single(viewer.LogicalImages).Content.Content.ToArray());
        var (path, exportedTriangles) = GltfModelExporter.Save(document, artwork.Root, "effect",
            TestContext.Current.CancellationToken);
        Assert.NotNull(path);
        Assert.Equal(2, exportedTriangles);
        var exported = ModelRoot.Load(path);
        Assert.Null(Assert.Single(exported.LogicalMaterials).Extras?["blend"]);
        var exportedTexture = Assert.Single(exported.LogicalMaterials).FindChannel("BaseColor")!.Value.Texture!;
        using var baked = SixLabors.ImageSharp.Image.Load<Rgba32>(exportedTexture.PrimaryImage.Content.Content.Span);
        Assert.Equal((byte)0x33, baked[1, 0].A);
        Assert.Equal((byte)0x11, baked[1, 0].R);
        Assert.Equal(originalImage, sourceImage);
        Assert.Equal(ModelAlphaMode.Add, document.Materials[0].AlphaMode);
        Assert.Equal(new Vector4(1, 1, 1, strength), document.Materials[0].BaseColor);
    }

    /// <summary>OMT provenance does not bypass unsupported game extensions or lighting and texture admission.</summary>
    /// <param name="capability">The unsupported behavior introduced after ordinary shape conversion.</param>
    [Theory]
    [InlineData("flipbook")]
    [InlineData("lit")]
    [InlineData("unknown-alpha")]
    [InlineData("missing-image")]
    public void UnsupportedContentStillRequiresExistingViewer(string capability)
    {
        var document = OmSceneBuilder.BuildScene(Container([]), "extended");
        switch (capability)
        {
            case "flipbook":
                document.Nodes.Add(new ModelNode { Name = "extra", Flipbook = new ModelFlipbook(1, 0, 2, 100) });
                document.Scenes[0].RootNodeIndices.Add(document.Nodes.Count - 1);
                break;
            case "lit": document.Materials[0].Unlit = false; break;
            case "unknown-alpha": document.Materials[0].AlphaMode = (ModelAlphaMode)99; break;
            case "missing-image": document.Materials[0].TextureIndex = 0; break;
        }
        Assert.False(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason,
            TestContext.Current.CancellationToken));
        Assert.Null(scene);
        Assert.False(string.IsNullOrWhiteSpace(reason));
    }

    /// <summary>Encodes a small version-two container with duplicate names, shared material links and optional canvas data.</summary>
    internal static byte[] Container(byte[] canvas, Vector3? alternateNormal = null, Vector3? polygonNormal = null)
    {
        using var stream = new MemoryStream();
        stream.Write("0MF2"u8);
        Word(stream, 0);
        var chunks = new List<(string Type, int Id, string Name, byte[] Bytes)>
        {
            ("3DSh", 1, "repeated", Shape(10, alternateNormal, polygonNormal)),
            ("3DSh", 2, "repeated", Shape(10, alternateNormal, polygonNormal)),
            ("3DSh", 3, "collision", Shape(-1)), ("3DSh", 4, "deleted", Shape(99)),
            ("3DMa", 10, "surface", Material())
        };
        if (canvas.Length > 0) chunks.Add(("Canv", 42, "artwork", canvas));
        var offsets = new List<int>();
        foreach (var chunk in chunks)
        {
            offsets.Add((int)stream.Position);
            stream.Write(chunk.Bytes);
        }
        var directory = (int)stream.Position;
        Word(stream, canvas.Length > 0 ? 3 : 2);
        foreach (var group in chunks.Select((chunk, index) => (chunk, index)).GroupBy(static item => item.chunk.Type))
        {
            stream.Write(Encoding.ASCII.GetBytes(group.Key));
            Word(stream, group.Count());
            foreach (var (chunk, index) in group)
            {
                Word(stream, chunk.Id);
                Word(stream, offsets[index]);
                Word(stream, chunk.Bytes.Length);
                var name = Encoding.ASCII.GetBytes(chunk.Name);
                stream.WriteByte((byte)name.Length);
                stream.Write(name);
            }
        }
        Word(stream, 0);
        var bytes = stream.ToArray();
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(4), directory);
        return bytes;
    }

    /// <summary>Encodes one version-two triangle with a real optional material stream link and out-of-unit U coordinates.</summary>
    private static byte[] Shape(int materialId, Vector3? alternateNormal = null, Vector3? polygonNormal = null)
    {
        using var stream = new MemoryStream();
        stream.Write("3DSP"u8);
        Word(stream, 2);
        stream.Write(new byte[38]);
        Word(stream, 3);
        Vector(stream, 1, 2, 6);
        Vector(stream, 3, 2, 6);
        Vector(stream, 1, 4, 6);
        Word(stream, 1);
        stream.Write(new byte[20]);
        HalfWord(stream, 3);
        for (var corner = 0; corner < 3; corner++)
        {
            Word(stream, corner);
            Float(stream, corner == 1 ? 2 : 0);
            Float(stream, corner == 2 ? 0 : -1);
            Word(stream, corner == 1 && alternateNormal.HasValue ? 1 : 0);
        }
        var polygon = polygonNormal ?? -Vector3.UnitZ;
        Vector(stream, polygon.X, polygon.Y, polygon.Z);
        HalfWord(stream, materialId < 0 ? (short)0 : (short)1);
        if (materialId >= 0)
        {
            HalfWord(stream, 1);
            stream.Write("3DMa"u8);
            Word(stream, materialId);
        }
        Word(stream, 0);
        Word(stream, alternateNormal.HasValue ? 2 : 1);
        Vector(stream, 0, 0, -1);
        if (alternateNormal is { } alternate) Vector(stream, alternate.X, alternate.Y, alternate.Z);
        return stream.ToArray();
    }

    /// <summary>Encodes a version-one textured material with red diffuse tint and an explicit canvas link.</summary>
    private static byte[] Material()
    {
        using var stream = new MemoryStream();
        HalfWord(stream, 1);
        HalfWord(stream, 2);
        Float(stream, 0);
        HalfWord(stream, 0);
        stream.Write(new byte[6]);
        HalfWord(stream, -1);
        HalfWord(stream, 0);
        HalfWord(stream, 0);
        stream.Write(new byte[12]);
        HalfWord(stream, 0);
        HalfWord(stream, 0);
        HalfWord(stream, 1);
        HalfWord(stream, 1);
        stream.Write("Canv"u8);
        Word(stream, 42);
        stream.Write(new byte[8]);
        return stream.ToArray();
    }

    /// <summary>Writes a source-space vector without invoking the production coordinate converter.</summary>
    private static void Vector(Stream stream, float x, float y, float z)
    {
        Float(stream, x);
        Float(stream, y);
        Float(stream, z);
    }

    /// <summary>Writes one IEEE single in the independently specified big-endian source format.</summary>
    private static void Float(Stream stream, float value) => Word(stream, BitConverter.SingleToInt32Bits(value));

    /// <summary>Writes a signed field whose bits also represent unsigned OMT counts and identities.</summary>
    private static void Word(Stream stream, int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        stream.Write(bytes);
    }

    /// <summary>Writes a two-byte flag, color channel or version value in source byte order.</summary>
    private static void HalfWord(Stream stream, short value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteInt16BigEndian(bytes, value);
        stream.Write(bytes);
    }
}
