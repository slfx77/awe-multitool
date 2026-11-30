using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks the retired rigid writer's observable policies against source geometry and analytic poses.</summary>
public sealed class SharedGltfRigidRetirementTests
{
    private static readonly float[] NameClock = [0, 1];
    private static readonly float[] OtherClock = [0, 4];

    /// <summary>Generic rigid output composes raw matrices, ignores conflicting TRS and retains shared mesh instances.</summary>
    /// <param name="disk">Whether to exercise staged Save rather than browser GLB production.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RawWorldPlacementsIgnoreLocalTrsAndKeepInstances(bool disk)
    {
        var source = Fixture();
        source.Nodes[0] = new ModelNode
        {
            Name = "parent",
            Transform = Matrix4x4.CreateTranslation(10, 0, 0),
            LocalTrs = new ModelTrs(new Vector3(100, 0, 0), Quaternion.Identity, Vector3.One),
            ChildNodeIndices = { 1, 2 }
        };
        source.Nodes[1] = new ModelNode
        {
            Name = "first",
            MeshIndex = 0,
            Transform = Matrix4x4.CreateTranslation(0, 2, 0),
            LocalTrs = new ModelTrs(new Vector3(0, 200, 0), Quaternion.Identity, Vector3.One)
        };
        source.Nodes.Add(new ModelNode { Name = "second", MeshIndex = 0, Transform = Matrix4x4.CreateTranslation(-4, 0, 0) });
        var original = source.Nodes.ToArray();
        var graph = Export(source, disk, 2);
        var first = MeshNode(graph, "first");
        var second = MeshNode(graph, "second");
        Assert.Equal(Matrix4x4.CreateTranslation(10, 2, 0), first.WorldMatrix);
        Assert.Equal(Matrix4x4.CreateTranslation(6, 0, 0), second.WorldMatrix);
        Assert.Same(first.Mesh, second.Mesh);
        AssertGeometry(source.Meshes[0].Primitives[0], first.Mesh!.Primitives[0]);
        AssertWorldPoints(first, new Vector3(10, 2, 0));
        AssertWorldPoints(second, new Vector3(6, 0, 0));
        Assert.Equal(original, source.Nodes);
        Assert.Equal(new Vector3(100, 0, 0), source.Nodes[0].LocalTrs!.Value.Translation);
    }

    /// <summary>Without skins the old rigid path ignored vertex bindings and all ordinary skeletal channels.</summary>
    /// <param name="disk">Whether to exercise staged Save.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NoSkinDocumentIgnoresBindingsAndStandardClips(bool disk)
    {
        var source = Fixture();
        var primitive = source.Meshes[0].Primitives[0];
        var invalid = new ModelVertexSkin(new Vector4(float.NaN), new Vector4(float.NaN));
        source.Meshes[0].Primitives[0] = new ModelPrimitive
        {
            Name = primitive.Name,
            MaterialIndex = 0,
            Vertices = primitive.Vertices,
            Indices = primitive.Indices,
            VertexSkin = [invalid]
        };
        source.Nodes[1] = new ModelNode { Name = "first", MeshIndex = 0, SkinIndex = 999 };
        var clip = new ModelSkeletalAnimation { Name = "ignored", Duration = float.NaN };
        clip.Tracks.Add(new ModelBoneTrack(999, [float.NaN], [new Vector3(float.NaN)], null, null));
        source.SkeletalAnimations.Add(clip);
        var graph = Export(source, disk, 1);
        Assert.Empty(graph.LogicalAnimations);
        Assert.Empty(graph.LogicalSkins);
        var output = Assert.Single(MeshNode(graph, "first").Mesh!.Primitives);
        Assert.Null(output.GetVertexAccessor("JOINTS_0"));
        Assert.Null(output.GetVertexAccessor("WEIGHTS_0"));
        AssertGeometry(primitive, output);
        Assert.Same(clip, Assert.Single(source.SkeletalAnimations));
        Assert.Equal(invalid, Assert.Single(source.Meshes[0].Primitives[0].VertexSkin!));
        Assert.Equal(999, source.Nodes[1].SkinIndex);
    }

    /// <summary>Only the first accepted root path controls a repeated node's world matrix and inherited sky flag.</summary>
    /// <param name="disk">Whether to exercise staged Save.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FirstVisitControlsRepeatedPlacementsAndSky(bool disk)
    {
        var source = Fixture();
        source.Nodes[0] = new ModelNode
        {
            Name = "sky parent",
            Transform = Matrix4x4.CreateTranslation(10, 0, 0),
            Sky = true,
            ChildNodeIndices = { 1, 1, -1, 999 }
        };
        source.Nodes.Add(new ModelNode
        {
            Name = "later parent",
            Transform = Matrix4x4.CreateTranslation(100, 0, 0),
            ChildNodeIndices = { 1, 3 }
        });
        source.Nodes.Add(new ModelNode { Name = "ordinary", MeshIndex = 0, Transform = Matrix4x4.CreateTranslation(0, 3, 0) });
        source.Scenes[0].RootNodeIndices.AddRange([2, 1]);
        var graph = Export(source, disk, 2);
        var first = MeshNode(graph, "first");
        var ordinary = MeshNode(graph, "ordinary");
        Assert.Equal(Matrix4x4.CreateTranslation(10, 0, 0), first.WorldMatrix);
        Assert.Equal(Matrix4x4.CreateTranslation(100, 3, 0), ordinary.WorldMatrix);
        Assert.True(first.Extras!["sky"]!.GetValue<bool>());
        Assert.Null(ordinary.Extras?["sky"]);
        Assert.Equal(2, graph.LogicalNodes.Count(static node => node.Mesh is not null));
        Assert.False(source.Nodes[1].Sky);
        Assert.Equal(4, source.Nodes[0].ChildNodeIndices.Count);
    }

    /// <summary>Unreachable malformed transforms, geometry, bindings and clocks remain inert during rigid export.</summary>
    /// <param name="disk">Whether to exercise staged Save.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnreachableMalformedDataDoesNotBlockVisibleGeometry(bool disk)
    {
        var source = Fixture();
        var invalidTransform = Matrix4x4.Identity;
        invalidTransform.M11 = float.NaN;
        source.Nodes.Add(new ModelNode
        {
            Name = "unused",
            MeshIndex = 1,
            Transform = invalidTransform,
            LocalTrs = new ModelTrs(new Vector3(float.NaN), Quaternion.Identity, Vector3.One),
            ChildNodeIndices = { 999 }
        });
        var invalid = new ModelMesh { Name = "unused", FrameTimes = [float.NaN] };
        invalid.Primitives.Add(new ModelPrimitive
        {
            Name = "bad",
            MaterialIndex = 0,
            Vertices = [new(new Vector3(float.NaN), Vector3.Zero, Vector4.One, Vector2.Zero)],
            Indices = [0]
        });
        source.Meshes.Add(invalid);
        var graph = Export(source, disk, 1);
        AssertGeometry(source.Meshes[0].Primitives[0], Assert.Single(MeshNode(graph, "first").Mesh!.Primitives));
        Assert.DoesNotContain(graph.LogicalNodes, static node => node.Name == "unused" && node.Mesh is not null);
        Assert.True(float.IsNaN(source.Nodes[2].Transform.M11));
        Assert.Same(invalid, source.Meshes[1]);
    }

    /// <summary>No surviving triangle returns no output before invalid matrices or source metadata are inspected.</summary>
    /// <param name="disk">Whether to exercise staged Save.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EmptyGeometryPrecedesTransformAndMetadataValidation(bool disk)
    {
        var source = Fixture();
        var primitive = source.Meshes[0].Primitives[0];
        source.Meshes[0].Primitives[0] = new ModelPrimitive
        {
            Name = "stale",
            MaterialIndex = 0,
            Vertices = primitive.Vertices,
            Indices = [99, 98, 97]
        };
        source.Nodes[1] = new ModelNode { Name = "first", MeshIndex = 0, Transform = Matrix4x4.CreateScale(0) };
        source.ExtrasJson = "not-json";
        using var output = new ModelExportTestDirectory();
        if (disk)
        {
            var result = GltfModelExporter.Save(source, output.Root, "empty", TestContext.Current.CancellationToken);
            Assert.Null(result.OutputPath);
            Assert.Equal(0, result.Triangles);
        }
        else
        {
            var result = GltfModelExporter.BuildBrowserGlbBytes(source, TestContext.Current.CancellationToken);
            Assert.Null(result.GlbBytes);
            Assert.Equal(0, result.Triangles);
        }
        Assert.False(Directory.Exists(output.Root));
        Assert.Equal("not-json", source.ExtrasJson);
    }

    /// <summary>The old writer's singular-construction and shear-schema failures remain distinct for emitted placements.</summary>
    /// <param name="disk">Whether to exercise staged Save.</param>
    /// <param name="singular">Whether the matrix collapses an axis rather than shearing it.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void EmittedInvalidWorldMatricesKeepEstablishedExceptionTypes(bool disk, bool singular)
    {
        var source = Fixture();
        var matrix = Matrix4x4.Identity;
        if (singular) matrix.M11 = 0;
        else matrix.M12 = .5f;
        source.Nodes[1] = new ModelNode { Name = "first", MeshIndex = 0, Transform = matrix };
        using var output = new ModelExportTestDirectory();
        Action export = disk
            ? () => GltfModelExporter.Save(source, output.Root, "invalid", TestContext.Current.CancellationToken)
            : () => GltfModelExporter.BuildBrowserGlbBytes(source, TestContext.Current.CancellationToken);
        if (singular) Assert.Throws<ArgumentException>(export);
        else Assert.Throws<SharpGLTF.Validation.DataException>(export);
        Assert.False(Directory.Exists(output.Root));
        Assert.Equal(matrix, source.Nodes[1].Transform);
    }

    /// <summary>Generic rigid morphs retain first-nonempty name-clock lookup even when both local clocks are regular.</summary>
    /// <param name="disk">Whether to exercise staged Save.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DuplicateMeshNamesUseLegacyClockAndAnalyticPose(bool disk)
    {
        var source = Fixture();
        AddMorph(source.Meshes[0], Vector3.UnitZ);
        source.Meshes[0].FrameTimes = NameClock.ToArray();
        var second = new ModelMesh { Name = source.Meshes[0].Name, FrameTimes = OtherClock.ToArray() };
        second.Primitives.Add(Triangle());
        AddMorph(second, 2 * Vector3.UnitY);
        source.Meshes.Add(second);
        source.Nodes.Add(new ModelNode { Name = "second", MeshIndex = 1 });
        source.Nodes[0].ChildNodeIndices.Add(2);
        var graph = Export(source, disk, 2);
        var animation = Assert.Single(graph.LogicalAnimations);
        foreach (var name in new[] { "first", "second" })
        {
            var node = MeshNode(graph, name);
            var sampler = animation.FindMorphChannel(node).GetMorphSampler();
            Assert.Equal(NameClock, sampler.GetLinearKeys().Select(static key => key.Key));
            var weight = sampler.CreateCurveSampler().GetPoint(.5f)[0];
            Assert.Equal(.5f, weight);
            var primitive = Assert.Single(node.Mesh!.Primitives);
            var positions = primitive.GetVertexAccessor("POSITION").AsVector3Array();
            var deltas = primitive.GetMorphTargetAccessors(0)["POSITION"].AsVector3Array();
            var shift = name == "first" ? .5f * Vector3.UnitZ : Vector3.UnitY;
            Assert.Equal(shift, positions[0] + deltas[0] * weight);
            Assert.Equal(Vector3.UnitX + shift, positions[1] + deltas[1] * weight);
            Assert.Equal(Vector3.UnitY + shift, positions[2] + deltas[2] * weight);
        }
        Assert.Equal(OtherClock, source.Meshes[1].FrameTimes);
    }

    /// <summary>Custom enum values retain the old spherical and opaque fallbacks while flipbook aliases remain exact.</summary>
    /// <param name="disk">Whether to exercise staged Save.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CustomPresentationRetainsHistoricalAliases(bool disk)
    {
        var source = Fixture();
        source.Materials[0].AlphaMode = (ModelAlphaMode)99;
        source.Nodes[1] = new ModelNode
        {
            Name = "first",
            MeshIndex = 0,
            Billboard = (ModelBillboard)99,
            Flipbook = new ModelFlipbook(-7, 2, 3, 1250)
        };
        var graph = Export(source, disk, 1);
        var node = MeshNode(graph, "first");
        Assert.Equal("spherical", node.Extras!["billboard"]!.GetValue<string>());
        Assert.Equal("-7:2:3:1250", node.Extras!["flipbook"]!.GetValue<string>());
        Assert.Equal("OPAQUE", Assert.Single(graph.LogicalMaterials).Alpha.ToString());
        Assert.Equal((ModelBillboard)99, source.Nodes[1].Billboard);
        Assert.Equal((ModelAlphaMode)99, source.Materials[0].AlphaMode);
    }

    /// <summary>Malformed raw flipbook tags and ignored non-mask cutoff bits survive without inventing playback.</summary>
    /// <param name="disk">Whether to exercise staged Save.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InvalidFlipbookAndIgnoredCutoffRetainRawMetadata(bool disk)
    {
        var source = Fixture();
        var period = BitConverter.UInt32BitsToSingle(0x7FC01234);
        var cutoff = BitConverter.UInt32BitsToSingle(0xFFC05678);
        var node = new ModelNode { Name = "first", MeshIndex = 0, Flipbook = new ModelFlipbook(-7, 2, 0, period) };
        source.Nodes[1] = node;
        source.Materials[0].AlphaMode = (ModelAlphaMode)99;
        source.Materials[0].AlphaCutoff = cutoff;
        var graph = Export(source, disk, 1);
        var output = MeshNode(graph, "first");
        Assert.Equal("-7:2:0:NaN", output.Extras!["flipbook"]!.GetValue<string>());
        var flipbook = output.Extras["aweRigidPresentationProjection"]!["flipbook"]!;
        Assert.Equal("raw-browser-tag-only", flipbook["policy"]!.GetValue<string>());
        Assert.Equal(0, flipbook["count"]!.GetValue<int>());
        Assert.Equal("7FC01234", flipbook["periodMs"]!["float32Bits"]!.GetValue<string>());
        var material = Assert.Single(graph.LogicalMaterials);
        Assert.Equal("OPAQUE", material.Alpha.ToString());
        var materialProjection = material.Extras!["aweRigidMaterialProjection"]!;
        Assert.Equal(99, materialProjection["alphaMode"]!["sourceMode"]!.GetValue<int>());
        Assert.Equal("FFC05678", materialProjection["alphaCutoff"]!["float32Bits"]!.GetValue<string>());
        Assert.Empty(graph.LogicalAnimations);
        Assert.Same(node, source.Nodes[1]);
        Assert.Equal(0x7FC01234u, BitConverter.SingleToUInt32Bits(source.Nodes[1].Flipbook!.PeriodMs));
        Assert.Equal(0xFFC05678u, BitConverter.SingleToUInt32Bits(source.Materials[0].AlphaCutoff));
        Assert.Equal((ModelAlphaMode)99, source.Materials[0].AlphaMode);

        var strict = Fixture(ModelSourceKind.Omt);
        strict.Nodes[1] = node;
        strict.Materials[0] = source.Materials[0];
        Assert.False(ModelNeutralSceneAdapter.TryAdapt(strict, out _, out _, TestContext.Current.CancellationToken));
        Assert.False(ModelNeutralSceneAdapter.TryAdaptForNative(strict, out _, out var reason, TestContext.Current.CancellationToken));
        Assert.Contains("Flipbook", reason);
    }

    /// <summary>Creates a rigid triangle beneath one explicit parent root.</summary>
    /// <param name="sourceKind">The producer family, Generic unless testing strict native admission.</param>
    /// <returns>The minimal mutable source fixture with independent authored geometry.</returns>
    private static LegacyModelDocument Fixture(ModelSourceKind sourceKind = ModelSourceKind.Generic)
    {
        var source = new LegacyModelDocument
        {
            Name = "generic rigid",
            SourceKind = sourceKind,
            SourceIdentity = "fixture:rigid-retirement"
        };
        source.Materials.Add(new RenderMaterial { Name = "plain", Unlit = true });
        var mesh = new ModelMesh { Name = "same" };
        mesh.Primitives.Add(Triangle());
        source.Meshes.Add(mesh);
        source.Nodes.Add(new ModelNode { Name = "parent", ChildNodeIndices = { 1 } });
        source.Nodes.Add(new ModelNode { Name = "first", MeshIndex = 0 });
        var scene = new ModelScene { Name = "scene" };
        scene.RootNodeIndices.Add(0);
        source.Scenes.Add(scene);
        return source;
    }

    /// <summary>Creates one indexed unit triangle with finite authored appearance attributes.</summary>
    /// <returns>Owned vertices and indices reused only within the fixture.</returns>
    private static ModelPrimitive Triangle() => new()
    {
        Name = "triangle",
        MaterialIndex = 0,
        Indices = [0, 1, 2],
        Vertices = [new(Vector3.Zero, Vector3.UnitZ, Vector4.One, Vector2.Zero),
            new(Vector3.UnitX, Vector3.UnitZ, Vector4.One, Vector2.UnitX),
            new(Vector3.UnitY, Vector3.UnitZ, Vector4.One, Vector2.UnitY)]
    };

    /// <summary>Adds an independently specified constant delta to every vertex without sharing target arrays.</summary>
    /// <param name="mesh">The source mesh receiving one target.</param>
    /// <param name="delta">The expected per-vertex displacement.</param>
    private static void AddMorph(ModelMesh mesh, Vector3 delta)
    {
        var primitive = mesh.Primitives[0];
        mesh.Primitives[0] = new ModelPrimitive
        {
            Name = primitive.Name,
            MaterialIndex = primitive.MaterialIndex,
            Vertices = primitive.Vertices,
            Indices = primitive.Indices,
            MorphTargets = [new[] { delta, delta, delta }]
        };
    }

    /// <summary>Invokes actual browser or staged file output and requires the common graph writer.</summary>
    /// <param name="source">The unmodified prepared source.</param>
    /// <param name="disk">Whether to invoke Save.</param>
    /// <param name="triangles">The independently counted visible triangle instances.</param>
    /// <returns>The parsed production GLB.</returns>
    private static ModelRoot Export(LegacyModelDocument source, bool disk, int triangles)
    {
        byte[] bytes;
        if (disk)
        {
            using var output = new ModelExportTestDirectory();
            var result = GltfModelExporter.Save(source, output.Root, "rigid", TestContext.Current.CancellationToken);
            Assert.Equal(triangles, result.Triangles);
            bytes = File.ReadAllBytes(Assert.IsType<string>(result.OutputPath));
        }
        else
        {
            var result = GltfModelExporter.BuildBrowserGlbBytes(source, TestContext.Current.CancellationToken);
            Assert.Equal(triangles, result.Triangles);
            bytes = Assert.IsType<byte[]>(result.GlbBytes);
        }
        var graph = ModelRoot.ParseGLB(bytes);
        Assert.NotNull(graph.Extras?["multitoolSceneSource"]);
        return graph;
    }

    /// <summary>Resolves the exact named exported attachment without relying on generated node ordinals.</summary>
    /// <param name="graph">Actual parsed output.</param>
    /// <param name="name">The unique authored fixture node name.</param>
    /// <returns>The sole mesh-bearing occurrence with that name.</returns>
    private static Node MeshNode(ModelRoot graph, string name) =>
        Assert.Single(graph.LogicalNodes, node => node.Name == name && node.Mesh is not null);

    /// <summary>Checks indexed geometry directly against its original source arrays.</summary>
    /// <param name="source">The authored source primitive.</param>
    /// <param name="actual">The generated glTF primitive.</param>
    private static void AssertGeometry(ModelPrimitive source, MeshPrimitive actual)
    {
        Assert.Equal(source.Vertices.Select(static vertex => vertex.Position), actual.GetVertexAccessor("POSITION").AsVector3Array());
        Assert.Equal(source.Indices.Select(static index => (uint)index), actual.GetIndices());
    }

    /// <summary>Checks visible positions through the actual exported world transform against literal triangle offsets.</summary>
    /// <param name="node">The exported mesh attachment.</param>
    /// <param name="shift">The independently composed expected translation.</param>
    private static void AssertWorldPoints(Node node, Vector3 shift)
    {
        var positions = Assert.Single(node.Mesh!.Primitives).GetVertexAccessor("POSITION").AsVector3Array();
        Assert.Equal(shift, Vector3.Transform(positions[0], node.WorldMatrix));
        Assert.Equal(Vector3.UnitX + shift, Vector3.Transform(positions[1], node.WorldMatrix));
        Assert.Equal(Vector3.UnitY + shift, Vector3.Transform(positions[2], node.WorldMatrix));
    }
}
