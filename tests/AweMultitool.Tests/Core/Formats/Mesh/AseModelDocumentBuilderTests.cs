// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks source identity, coordinate, topology and snapshot ownership at the ASE reader boundary.</summary>
public sealed class AseModelDocumentBuilderTests
{
    /// <summary>World-space points and repeated labels survive without welding, rig filtering or double transforms.</summary>
    [Fact]
    public void KeepsSourceOrderRawCoordinatesAndEmptyRigNodes()
    {
        var frame = Frame();
        var scene = Scene([
            Object("same", [frame], Matrix4x4.CreateTranslation(100, 200, 300)),
            Object("Bip01", []), Object("same", [Frame()])]);
        var units = new SceneUnits(.0254, SceneValueProvenance.Authored, "Synthetic units only.");
        var result = AseModelDocumentBuilder.Build(scene, units, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(["same", "Bip01", "same"], result.Document.Nodes.Select(node => node.Name));
        Assert.Equal([0, 1, 2], result.Document.Scenes[0].RootNodeIndices);
        Assert.Null(result.Document.Nodes[1].MeshIndex);
        Assert.All(result.Document.Nodes, node => Assert.Equal(Matrix4x4.Identity, node.LocalTransform));
        Assert.Equal(frame.Vertices[0], result.Document.Meshes[0].Primitives[0].Vertices[0].Position);
        Assert.Same(units, result.Document.Units);
        Assert.Equal(Vector3.UnitZ, result.Document.SourceBasis!.Up);
        Assert.False(result.Document.SourceBasis.NormalizedByReader);
        var originalTransform = JsonNode.Parse(result.Document.NativeStates.First(state =>
            state.Kind == "awt.ase.object").PayloadJson)!["nodeTransform"]!.AsArray();
        Assert.Equal(100f, originalTransform[12]!.GetValue<float>());
        Assert.Equal(0, result.Objects[0].NodeIndex);
        Assert.Null(result.Objects[1].MeshIndex);
        Assert.Equal(1, result.Objects[2].MeshIndex);
    }

    /// <summary>Coincident and unused source points retain distinct identities and original positions.</summary>
    [Fact]
    public void KeepsUnusedPointsAndIndependentCoincidentPointIdentities()
    {
        var frame = Frame();
        frame.Vertices[1] = frame.Vertices[0];
        var result = AseModelDocumentBuilder.Build(Scene([Object("mesh", [frame])]), SceneUnits.Unknown,
            cancellationToken: TestContext.Current.CancellationToken);
        var primitive = Assert.Single(Assert.Single(result.Document.Meshes).Primitives);
        Assert.Equal(4, primitive.PointIndices!.PointCount);
        Assert.Equal([0, 1, 2], primitive.PointIndices.Values);
        var points = Assert.Single(primitive.Attributes, attribute => attribute.Name == "ase.points");
        Assert.Equal(4, points.Count);
        Assert.Equal(frame.Vertices[3].X, BinaryPrimitives.ReadSingleLittleEndian(points.GetTupleBytes(3)));
    }

    /// <summary>Material runs preserve original face order instead of regrouping separate runs by material.</summary>
    [Fact]
    public void KeepsFaceRunsAndSubmaterialOccurrences()
    {
        var original = Frame();
        var frame = new AseMeshFrame
        {
            Vertices = original.Vertices,
            Faces = [new(0, 1, 2, 1), new(2, 1, 0, 0), new(0, 2, 1, 1)],
            TexCoords = [],
            TexFaces = [],
            CornerNormals = []
        };
        var material = new AseMaterial
        {
            Name = "same",
            SubMaterials = [new() { Name = "same" }, new() { Name = "same" }]
        };
        var scene = Scene([new AseGeometryObject { Name = "mesh", MaterialRef = 0, Frames = [frame] }], [material]);
        var result = AseModelDocumentBuilder.Build(scene, SceneUnits.Unknown,
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(3, result.Document.Materials.Count);
        Assert.Equal([2, 1, 2], result.Document.Meshes[0].Primitives.Select(item => item.MaterialIndex));
        Assert.Equal([0, 1, 2], result.Objects[0].Primitives.Select(item => item.FirstSourceFace));
        Assert.Equal([0, 1], result.Materials[2].SourcePath);
        Assert.Equal([0, 2, 1], result.Document.Meshes[0].Primitives[2].PointIndices!.Values);
    }

    /// <summary>Every frame stays an absolute target with its own native ticks and an independent object's clock.</summary>
    [Fact]
    public void KeepsAbsoluteFramesAndAuthoredTickOffsets()
    {
        var first = Frame(2400);
        var second = Frame(7200, 10);
        var result = AseModelDocumentBuilder.Build(Scene([
            Object("same", [first, second]), Object("same", [Frame(0), Frame(9600, 20)])]), SceneUnits.Unknown,
            cancellationToken: TestContext.Current.CancellationToken);
        var track = Assert.Single(result.Document.Animations).MorphTracks[0];
        Assert.Equal([.5f, 1.5f], track.Times);
        Assert.Equal([1f, 0f, 0f, 1f], track.Weights);
        Assert.Equal(SceneInterpolation.Linear, track.Interpolation);
        Assert.Equal([0f, 2f], result.Document.Animations[0].MorphTracks[1].Times);
        var primitive = result.Document.Meshes[0].Primitives[0];
        Assert.Equal(2, primitive.MorphTargets.Count);
        Assert.Empty(primitive.MorphTargets[1].PositionDeltas);
        Assert.Equal(second.Vertices[0], primitive.MorphTargets[1].AbsolutePositions![0]);
        Assert.Equal([1f, 0f], result.Document.Meshes[0].MorphWeights);
        var metadata = JsonNode.Parse(result.Document.NativeStates.First(state =>
            state.Kind == "awt.ase.object").PayloadJson)!;
        Assert.Equal(2400, metadata["frameTicks"]![0]!.GetValue<int>());
        Assert.Contains("Assumed", result.Document.Animations[0].ExtrasJson, StringComparison.Ordinal);
    }

    /// <summary>Raw UVW and normals retain their original bits alongside the existing portable UV interpretation.</summary>
    [Fact]
    public void KeepsRawCornerAttributesAndOwnsAllSourceArrays()
    {
        var frame = TexturedFrame();
        var result = AseModelDocumentBuilder.Build(Scene([Object("mesh", [frame])]), SceneUnits.Unknown,
            cancellationToken: TestContext.Current.CancellationToken);
        var primitive = result.Document.Meshes[0].Primitives[0];
        Assert.Equal(frame.CornerNormals[0], primitive.Vertices[0].Normal);
        Assert.Equal(new Vector2(.25f, .25f), primitive.Vertices[0].TexCoord);
        var uvw = Assert.Single(primitive.Attributes, attribute => attribute.Semantic == "ase.source-texture-coordinate");
        Assert.Equal(.75f, BinaryPrimitives.ReadSingleLittleEndian(uvw.GetTupleBytes(0)[4..]));
        Assert.Equal(7f, BinaryPrimitives.ReadSingleLittleEndian(uvw.GetTupleBytes(0)[8..]));
        frame.Vertices[0] = new(999);
        frame.CornerNormals[0] = new(888);
        frame.SourceTexCoords[0] = new(777);
        Assert.Equal(new Vector3(1, 2, 3), primitive.Vertices[0].Position);
        Assert.Equal(new Vector3(0, 0, 2), primitive.Vertices[0].Normal);
        Assert.Equal(7f, BinaryPrimitives.ReadSingleLittleEndian(uvw.GetTupleBytes(0)[8..]));
        Assert.Equal(new Vector3(1, 2, 3), primitive.MorphTargets[0].AbsolutePositions![0]);
    }

    /// <summary>Normal declarations follow their explicit point identities even when their order differs from ABC.</summary>
    [Fact]
    public void AlignsNormalsByPointIdentityWithoutChangingNativeOrder()
    {
        var frame = TexturedFrame();
        frame.CornerNormalVertexIndices[0] = 2;
        frame.CornerNormalVertexIndices[1] = 0;
        frame.CornerNormalVertexIndices[2] = 1;
        var result = AseModelDocumentBuilder.Build(Scene([Object("mesh", [frame])]), SceneUnits.Unknown,
            cancellationToken: TestContext.Current.CancellationToken);
        var vertices = result.Document.Meshes[0].Primitives[0].Vertices;
        Assert.Equal(new[] { new Vector3(0, 0, 3), new Vector3(0, 0, 4), new Vector3(0, 0, 2) },
            vertices.Select(vertex => vertex.Normal));
        var raw = Assert.Single(result.Document.NativeStates, state => state.Kind == "awt.ase.frame.corner-normals");
        Assert.Equal(2f, BinaryPrimitives.ReadSingleLittleEndian(raw.CopyRawContent().AsSpan(8)));
    }

    /// <summary>Repeated point identities use distinct normal occurrences instead of collapsing a degenerate source face.</summary>
    [Fact]
    public void KeepsDistinctNormalOccurrencesForRepeatedFacePoint()
    {
        var frame = TexturedFrame();
        frame.Faces[0] = new(0, 0, 1, 0);
        frame.CornerNormalVertexIndices[0] = 0;
        frame.CornerNormalVertexIndices[1] = 1;
        frame.CornerNormalVertexIndices[2] = 0;
        var result = AseModelDocumentBuilder.Build(Scene([Object("mesh", [frame])]), SceneUnits.Unknown,
            cancellationToken: TestContext.Current.CancellationToken);
        var vertices = result.Document.Meshes[0].Primitives[0].Vertices;
        Assert.Equal(new[] { new Vector3(0, 0, 2), new Vector3(0, 0, 4), new Vector3(0, 0, 3) },
            vertices.Select(vertex => vertex.Normal));
        Assert.Equal([0, 0, 1], result.Document.Meshes[0].Primitives[0].PointIndices!.Values);
    }

    /// <summary>Changing topology fails before a changed triangle can disappear or be replaced by the base pose.</summary>
    [Fact]
    public void RejectsIncompatibleFrameTopology()
    {
        var second = Frame(4800);
        second.Faces[0] = new(0, 2, 1, 0);
        Assert.Throws<InvalidDataException>(() => AseModelDocumentBuilder.Build(
            Scene([Object("mesh", [Frame(), second])]), SceneUnits.Unknown,
            cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>Unsupported varying UVs do not silently inherit the first frame's coordinates.</summary>
    [Fact]
    public void RejectsAnimatedUvChanges()
    {
        var second = TexturedFrame(4800);
        second.TexCoords[0] = new(.8f, .2f);
        Assert.Throws<NotSupportedException>(() => AseModelDocumentBuilder.Build(
            Scene([Object("mesh", [TexturedFrame(), second])]), SceneUnits.Unknown,
            cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>Unclamped material scalars and duplicate declarations remain separate from the shared summary.</summary>
    [Fact]
    public void KeepsOriginalMaterialFactorsAndTransparency()
    {
        var scene = Scene([], [new() { Name = "raw", Diffuse = new(2, .5f, -.25f), Transparency = -.5f }]);
        var result = AseModelDocumentBuilder.Build(scene, SceneUnits.Unknown,
            cancellationToken: TestContext.Current.CancellationToken);
        var material = Assert.Single(result.Document.Materials);
        Assert.Equal(new Vector4(2, .5f, -.25f, 1.5f), material.Source!.BaseColor);
        var metadata = JsonNode.Parse(result.Document.NativeStates.First(state =>
            state.Kind == "awt.ase.material").PayloadJson)!;
        Assert.Equal(-.5f, metadata["transparency"]!.GetValue<float>());
    }

    /// <summary>An already-canceled build never resolves a texture or mutates its source.</summary>
    [Fact]
    public void CancellationPrecedesTextureResolution()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var called = false;
        Assert.Throws<OperationCanceledException>(() => AseModelDocumentBuilder.Build(
            Scene([], [new() { Name = "material" }]), SceneUnits.Unknown,
            _ => { called = true; return null; }, cancellationToken: cancellation.Token));
        Assert.False(called);
    }

    /// <summary>Builds a simple world-coordinate mesh with one deliberately unused point.</summary>
    private static AseMeshFrame Frame(int tick = 0, float offset = 0) => new()
    {
        TimeValue = tick,
        Vertices = [new(1 + offset, 2, 3), new(2 + offset, 2, 3), new(1 + offset, 3, 3), new(50 + offset, 60, 70)],
        Faces = [new(0, 1, 2, 0)],
        TexCoords = [],
        TexFaces = [],
        CornerNormals = []
    };

    /// <summary>Builds authored corner data with nonunit normals and a nonzero texture W component.</summary>
    private static AseMeshFrame TexturedFrame(int tick = 0) => new()
    {
        TimeValue = tick,
        Vertices = Frame().Vertices,
        Faces = [new(0, 1, 2, 0)],
        TexCoords = [new(.25f, .25f), new(.5f, .75f), new(.75f, .5f)],
        SourceTexCoords = [new(.25f, .75f, 7), new(.5f, .25f, 8), new(.75f, .5f, 9)],
        TexFaces = [new(0, 1, 2)],
        CornerNormals = [new(0, 0, 2), new(0, 0, 3), new(0, 0, 4)],
        FaceNormals = [new(0, 0, 5)],
        CornerNormalVertexIndices = [0, 1, 2]
    };

    /// <summary>Creates an exact parser object without supplying a material by inference.</summary>
    private static AseGeometryObject Object(string name, AseMeshFrame[] frames, Matrix4x4? transform = null) => new()
    {
        Name = name,
        Frames = frames,
        NodeTransform = transform ?? Matrix4x4.Identity
    };

    /// <summary>Creates a scene with explicit synthetic timing and an opaque identity.</summary>
    private static AseScene Scene(AseGeometryObject[] objects, AseMaterial[]? materials = null) => new()
    {
        Name = "source",
        SourceIdentity = "fixture:ase",
        Objects = objects,
        Materials = materials ?? [],
        FirstFrame = 0,
        LastFrame = 60,
        FrameSpeed = 30,
        TicksPerFrame = 160
    };
}
