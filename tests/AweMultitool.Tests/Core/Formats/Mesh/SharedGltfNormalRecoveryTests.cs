using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Conversion;
using SharpGLTF.Schema2;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks explicitly disclosed unlit normal placeholders without changing source or native admission.</summary>
public sealed class SharedGltfNormalRecoveryTests
{
    private static readonly uint[] OriginalBits = [0x7FC01234, 0xFF800000, 0x80000000];
    private static readonly string[] OriginalBitStrings = ["7FC01234", "FF800000", "80000000"];

    /// <summary>Rigid and fully influenced skins retain every triangle and attribute, including degenerate geometry.</summary>
    /// <param name="skinned">Whether every vertex carries five complete influences.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnlitPlaceholdersPreserveGeometryAndSourceBits(bool skinned)
    {
        var token = TestContext.Current.CancellationToken;
        var source = Fixture(skinned);
        var original = source.Meshes[0].Primitives[0];
        var vertices = original.Vertices.ToArray();
        Assert.False(ModelNeutralSceneAdapter.TryAdaptForNative(source, out _, out var nativeReason, token));
        Assert.Contains("nonfinite normal", nativeReason);

        var prepared = AweExportNormalRecovery.Prepare(source, token);
        var primitive = prepared.Meshes[0].Primitives[0];
        Assert.NotSame(source, prepared);
        Assert.Same(original.Indices, primitive.Indices);
        Assert.Same(original.VertexSkin, primitive.VertexSkin);
        Assert.Same(original.MorphTargets, primitive.MorphTargets);
        Assert.Equal(Vector3.UnitZ, primitive.Vertices[0].Normal);
        Assert.Equal(Vector3.UnitZ, primitive.Vertices[3].Normal);
        Assert.Equal(vertices[1], primitive.Vertices[1]);
        Assert.Equal(vertices[2], primitive.Vertices[2]);
        Assert.Equal("awe.export.unlit-normal-placeholders", Assert.Single(prepared.Diagnostics).Code);
        Assert.Empty(source.Diagnostics);

        var encoded = GltfModelExporter.BuildExportGlbBytes(source, token);
        Assert.Equal(2, encoded.Triangles);
        var graph = ModelRoot.ParseGLB(Assert.IsType<byte[]>(encoded.GlbBytes));
        var exported = Assert.Single(Assert.Single(graph.LogicalMeshes).Primitives);
        Assert.Equal(original.Indices, exported.GetIndexAccessor().AsIndicesArray().Select(static value => (int)value));
        Assert.Equal(vertices.Select(static vertex => vertex.Position), exported.GetVertexAccessor("POSITION").AsVector3Array());
        Assert.Equal(vertices.Select(static vertex => vertex.TexCoord), exported.GetVertexAccessor("TEXCOORD_0").AsVector2Array());
        Assert.Equal(primitive.Vertices.Select(static vertex => vertex.Normal), exported.GetVertexAccessor("NORMAL").AsVector3Array());
        Assert.Equal("kept", exported.Extras!["author"]!.GetValue<string>());
        AssertProvenance(exported.Extras["aweNormalRecovery"]!);
        if (skinned)
        {
            Assert.Single(graph.LogicalSkins);
            var binding = original.VertexSkin![0].AllInfluences!;
            Assert.Equal(5, binding.Count);
            for (var set = 0; set < 2; set++)
            {
                var joints = exported.GetVertexAccessor("JOINTS_" + set).AsVector4Array();
                var weights = exported.GetVertexAccessor("WEIGHTS_" + set).AsVector4Array();
                for (var vertex = 0; vertex < original.Vertices.Length; vertex++)
                    for (var lane = 0; lane < 4; lane++)
                    {
                        var influence = set * 4 + lane;
                        Assert.Equal(influence < binding.Count ? binding[influence].JointIndex : 0, joints[vertex][lane]);
                        Assert.Equal(influence < binding.Count ? binding[influence].Weight : 0, weights[vertex][lane]);
                    }
            }
        }
        Assert.Same(original, source.Meshes[0].Primitives[0]);
        Assert.Equal(vertices, original.Vertices);
        Assert.Equal(OriginalBits, Bits(original.Vertices[0].Normal));
        Assert.Equal("{\"author\":\"kept\"}", original.ExtrasJson);
        Assert.False(ModelNeutralSceneAdapter.TryAdaptForNative(source, out _, out _, token));
    }

    /// <summary>Geometry compaction retains original vertex identities in each placeholder receipt.</summary>
    [Fact]
    public void CompactedGeometryRetainsOriginalVertexIds()
    {
        var source = Fixture(false);
        var original = source.Meshes[0].Primitives[0];
        source.Meshes[0].Primitives[0] = Copy(original, indices: [3, 3, 3, 2, 0, 1, 0, 99, 1]);
        var token = TestContext.Current.CancellationToken;
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForExport(source, out var scene, out var reason, token), reason);
        var metadata = JsonNode.Parse(scene!.Meshes[0].Primitives[0].ExtrasJson!)!["aweNormalRecovery"]!;
        var rows = metadata["vertices"]!.AsArray();
        Assert.Equal(2, rows.Count);
        Assert.Equal(3, rows[0]!["sourceVertex"]!.GetValue<int>());
        Assert.Equal(0, rows[0]!["exportVertex"]!.GetValue<int>());
        Assert.Equal(0, rows[1]!["sourceVertex"]!.GetValue<int>());
        Assert.Equal(2, rows[1]!["exportVertex"]!.GetValue<int>());
    }

    /// <summary>Lit or absent materials never acquire an unlit-only placeholder or relaxed native admission.</summary>
    /// <param name="missingMaterial">Whether the primitive has no explicit material.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LitOrMissingMaterialRemainsUnsupported(bool missingMaterial)
    {
        var source = Fixture(false);
        source.Materials[0] = new RenderMaterial { Name = "lit", Unlit = false };
        if (missingMaterial) source.Meshes[0].Primitives[0] = Copy(source.Meshes[0].Primitives[0], material: -1);
        var token = TestContext.Current.CancellationToken;
        Assert.Same(source, AweExportNormalRecovery.Prepare(source, token));
        Assert.False(ModelNeutralSceneAdapter.TryAdaptForExport(source, out _, out var reason, token));
        Assert.Contains("nonfinite normal", reason);
    }

    /// <summary>A finite zero remains the existing strict incident-geometry error, even under unlit material.</summary>
    [Fact]
    public void FiniteZeroIsNotReplacedByTheNonfinitePolicy()
    {
        var source = Fixture(false);
        source.Meshes[0].Primitives[0].Vertices[3] = source.Meshes[0].Primitives[0].Vertices[3] with { Normal = Vector3.Zero };
        var prepared = AweExportNormalRecovery.Prepare(source, TestContext.Current.CancellationToken);
        Assert.Equal(Vector3.Zero, prepared.Meshes[0].Primitives[0].Vertices[3].Normal);
        var error = Assert.Throws<InvalidDataException>(() =>
            ModelNeutralSceneAdapter.TryAdaptForExport(source, out _, out _, TestContext.Current.CancellationToken));
        Assert.Contains("no nonzero incident area sum", error.Message);
    }

    /// <summary>Reserved or nonobject source metadata is rejected before any source vertex is changed.</summary>
    /// <param name="extras">Conflicting source metadata.</param>
    [Theory]
    [InlineData("{\"aweNormalRecovery\":{}}")]
    [InlineData("[]")]
    public void MetadataCollisionPreservesOriginalSource(string extras)
    {
        var source = Fixture(false);
        source.Meshes[0].Primitives[0] = Copy(source.Meshes[0].Primitives[0], extras: extras);
        Assert.Throws<InvalidDataException>(() => AweExportNormalRecovery.Prepare(source, TestContext.Current.CancellationToken));
        Assert.Equal(extras, source.Meshes[0].Primitives[0].ExtrasJson);
        Assert.Equal(OriginalBits, Bits(source.Meshes[0].Primitives[0].Vertices[0].Normal));
        Assert.Empty(source.Diagnostics);
    }

    /// <summary>Cancellation precedes snapshot publication without altering normals or provenance.</summary>
    [Fact]
    public void CancellationPreservesSource()
    {
        var source = Fixture(true);
        var original = source.Meshes[0].Primitives[0];
        var token = new CancellationToken(canceled: true);
        var error = Assert.Throws<OperationCanceledException>(() => AweExportNormalRecovery.Prepare(source, token));
        Assert.Equal(token, error.CancellationToken);
        Assert.Same(original, source.Meshes[0].Primitives[0]);
        Assert.Equal(OriginalBits, Bits(original.Vertices[0].Normal));
        Assert.Empty(source.Diagnostics);
    }

    /// <summary>Creates a normal triangle and a degenerate triangle with independently invalid normals.</summary>
    /// <param name="skinned">Whether to retain a complete five-joint influence palette and animation.</param>
    /// <returns>A source with exact NaN payloads, finite authored normals, and explicit unlit shading.</returns>
    private static LegacyModelDocument Fixture(bool skinned)
    {
        var source = skinned ? SharedGltfExportTests.FullInfluenceSkin(ModelSourceKind.Granny1, 5, false)
            : new LegacyModelDocument { Name = "unlit normals", SourceKind = ModelSourceKind.Granny1 };
        if (!skinned)
        {
            source.Materials.Add(new RenderMaterial { Name = "unlit", Unlit = true });
            source.Meshes.Add(new ModelMesh { Name = "normal slots" });
            source.Nodes.Add(new ModelNode { Name = "mesh", MeshIndex = 0 });
        }
        var binding = skinned ? source.Meshes[0].Primitives[0].VertexSkin![0] : default;
        var invalid = new Vector3(BitConverter.UInt32BitsToSingle(OriginalBits[0]),
            BitConverter.UInt32BitsToSingle(OriginalBits[1]), BitConverter.UInt32BitsToSingle(OriginalBits[2]));
        var primitive = new ModelPrimitive
        {
            Name = "triangle and degenerate",
            MaterialIndex = 0,
            Vertices = [new(Vector3.Zero, invalid, Vector4.One, Vector2.Zero),
                new(Vector3.UnitX, Vector3.UnitY, Vector4.One, Vector2.UnitX),
                new(Vector3.UnitY, -Vector3.UnitZ, Vector4.One, Vector2.UnitY),
                new(2 * Vector3.UnitX, new Vector3(float.PositiveInfinity, 0, 0), Vector4.One, Vector2.One)],
            Indices = [0, 1, 2, 3, 3, 3],
            VertexSkin = skinned ? [binding, binding, binding, binding] : null,
            ExtrasJson = "{\"author\":\"kept\"}"
        };
        source.Meshes[0].Primitives.Clear();
        source.Meshes[0].Primitives.Add(primitive);
        return source;
    }

    /// <summary>Changes selected fixture properties while borrowing all unaffected attributes.</summary>
    /// <param name="source">The source primitive.</param><param name="indices">Optional replacement indices.</param>
    /// <param name="material">Optional explicit material index.</param><param name="extras">Optional metadata.</param>
    /// <returns>An independent wrapper borrowing unchanged buffers.</returns>
    private static ModelPrimitive Copy(ModelPrimitive source, int[]? indices = null, int? material = null, string? extras = null) => new()
    {
        Name = source.Name,
        MaterialIndex = material ?? source.MaterialIndex,
        Vertices = source.Vertices,
        Indices = indices ?? source.Indices,
        VertexSkin = source.VertexSkin,
        MorphTargets = source.MorphTargets,
        ExtrasJson = extras ?? source.ExtrasJson
    };

    /// <summary>Checks that serialized provenance distinguishes storage placeholders from reconstructed directions.</summary>
    /// <param name="metadata">The actual GLB primitive recovery metadata.</param>
    private static void AssertProvenance(JsonNode metadata)
    {
        Assert.Equal("unlit-nonfinite-normal-placeholder", metadata["policy"]!.GetValue<string>());
        Assert.Equal(0, metadata["unlitShadingErrorBound"]!.GetValue<int>());
        Assert.False(metadata["sourceDirectionRecovered"]!.GetValue<bool>());
        Assert.Null(metadata["relightingAngularErrorBoundRadians"]);
        var rows = metadata["vertices"]!.AsArray();
        Assert.Equal(2, rows.Count);
        Assert.Equal(0, rows[0]!["sourceVertex"]!.GetValue<int>());
        Assert.Equal(3, rows[1]!["sourceVertex"]!.GetValue<int>());
        Assert.Equal(OriginalBitStrings,
            rows[0]!["originalFloat32Bits"]!.AsArray().Select(static value => value!.GetValue<string>()));
    }

    /// <summary>Reads exact normal components without changing NaN payloads or signed zero.</summary>
    /// <param name="normal">The original Float32 normal.</param><returns>Ordered X, Y and Z bit patterns.</returns>
    private static uint[] Bits(Vector3 normal) => [BitConverter.SingleToUInt32Bits(normal.X),
        BitConverter.SingleToUInt32Bits(normal.Y), BitConverter.SingleToUInt32Bits(normal.Z)];
}
