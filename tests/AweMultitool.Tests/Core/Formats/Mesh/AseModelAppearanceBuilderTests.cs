// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks the direct prepared ASE scene against independently built legacy behavior and explicit pose expectations.</summary>
public sealed class AseModelAppearanceBuilderTests
{
    /// <summary>The committed untextured fixture keeps exact geometry, material appearance and duplicate placement names.</summary>
    [Fact]
    public void UntexturedFixtureMatchesIndependentLegacyAppearance()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "native-unlit-placements.ase");
        var actual = Build(AseParser.ParseFile(path));
        var expected = Legacy(AseParser.ParseFile(path));
        AssertAppearance(expected, actual);
        Assert.Equal(["duplicate", "duplicate"], actual.Nodes.Select(node => node.Name));
        Assert.Equal(new Vector3(-3, -1, 0), actual.Meshes[0].Primitives[0].Vertices[0].Position);
        Assert.Equal(new Vector4(.8f, .4f, .2f, 1), Assert.Single(actual.Materials).BaseColor);
        Assert.Empty(actual.Images);
        Assert.Empty(actual.Animations);
        Assert.All(actual.Nodes, node => Assert.Equal(Matrix4x4.Identity, node.LocalTransform));
    }

    /// <summary>Donor triangles are adopted only by the established post-weld area rule; UV borrowing remains independent.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DonorTopologyAndSurfaceMatchEstablishedRules(bool adopt)
    {
        var original = Scene([Object("mesh", [Square()])]);
        var donor = Donor(adopt);
        var originalPositions = original.Objects[0].Frames[0].Vertices.ToArray();
        var donorPositions = donor.Objects[0].Frames[0].Vertices.ToArray();
        var actual = Build(original, donor);
        var expected = Legacy(Scene([Object("mesh", [Square()])]), Donor(adopt));
        AssertAppearance(expected, actual);
        var primitive = Assert.Single(Assert.Single(actual.Meshes).Primitives);
        Assert.Equal(new Vector2(.75f, .5f), primitive.Vertices[1].TexCoord);
        Assert.Equal(adopt ? new Vector3(1, 0, -1) : new Vector3(0, 0, -1), primitive.Vertices[2].Position);
        Assert.Equal(adopt ? Vector3.UnitY : Vector3.UnitX, primitive.Vertices[0].Normal);
        Assert.Equal(originalPositions, original.Objects[0].Frames[0].Vertices);
        Assert.Equal(donorPositions, donor.Objects[0].Frames[0].Vertices);
        Assert.Empty(original.Objects[0].Frames[0].TexCoords);
        Assert.Equal(new Vector4(.7f, .3f, .1f, .75f), Assert.Single(actual.Materials).BaseColor);
        var derivation = JsonNode.Parse(actual.Nodes[0].ExtrasJson!)!["aweAseAppearance"]!;
        Assert.Equal(adopt, derivation["donorTopologyAdopted"]!.GetValue<bool>());
    }

    /// <summary>A donor with a different point domain cannot lend either topology or texture coordinates.</summary>
    [Fact]
    public void IncompatibleDonorLeavesOriginalSurfaceFallback()
    {
        var original = Scene([Object("mesh", [Square()])]);
        var mismatch = Scene([Object("donor", [Frame([Vector3.Zero, Vector3.UnitX, Vector3.UnitY],
            [new(0, 1, 2, 0)], texCoords: [Vector2.Zero, Vector2.One, Vector2.UnitX], texFaces: [new(0, 1, 2)])])]);
        var actual = Build(original, mismatch);
        var expected = Legacy(Scene([Object("mesh", [Square()])]), mismatch);
        AssertAppearance(expected, actual);
        Assert.All(actual.Meshes[0].Primitives[0].Vertices, vertex => Assert.Equal(Vector2.Zero, vertex.TexCoord));
        Assert.Equal(Vector3.UnitX, actual.Meshes[0].Primitives[0].Vertices[0].Normal);
    }

    /// <summary>Morphs stay relative to the first pose and the original 4,800-tick clock selects the last coincident frame.</summary>
    [Fact]
    public void RelativeMorphsKeepAbsoluteClockAndLastCoincidentPose()
    {
        var input = Animated();
        var actual = Build(input);
        var expected = Legacy(Animated());
        AssertAppearance(expected, actual);
        var primitive = Assert.Single(Assert.Single(actual.Meshes).Primitives);
        Assert.Equal(3, primitive.MorphTargets.Count);
        Assert.All(primitive.MorphTargets, target =>
        {
            Assert.Null(target.AbsolutePositions);
            Assert.Null(target.NormalDeltas);
        });
        Assert.Equal(new Vector3(0, 1, 0), primitive.MorphTargets[0].PositionDeltas[0]);
        Assert.Equal(new Vector3(0, 2, 0), primitive.MorphTargets[1].PositionDeltas[0]);
        var track = Assert.Single(Assert.Single(actual.Animations).MorphTracks);
        Assert.Equal([.5f, 1.5f, 2f], track.Times);
        Assert.Equal([0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f], track.Weights);
        Assert.Equal(SceneInterpolation.Linear, track.Interpolation);
        Assert.Equal(2f, actual.Animations[0].DurationSeconds);
        var evaluator = new ScenePoseEvaluator(actual, TestContext.Current.CancellationToken);
        var pose = evaluator.CreateWorkspace(0, TestContext.Current.CancellationToken);
        evaluator.EvaluateClip(pose, 0, 1.5f, TestContext.Current.CancellationToken);
        Assert.Equal(new Vector3(0, 2, 0), pose.GetWorldPositions(0).Span[0]);
        evaluator.EvaluateClip(pose, 0, 1f, TestContext.Current.CancellationToken);
        Assert.Equal(new Vector3(0, 1, 0), pose.GetWorldPositions(0).Span[0]);
        evaluator.EvaluateClip(pose, 0, 1.5f, TestContext.Current.CancellationToken);
        Assert.Equal(new Vector3(0, 2, 0), pose.GetWorldPositions(0).Span[0]);
    }

    /// <summary>Boundary welding matches the established presentation while all caller-owned position frames remain unchanged.</summary>
    [Fact]
    public void WeldingUsesIndependentCopiesOfEveryAnimationFrame()
    {
        var input = Weldable();
        var positions = input.Objects[0].Frames.Select(frame => frame.Vertices.ToArray()).ToArray();
        var normals = input.Objects[0].Frames.Select(frame => frame.CornerNormals.ToArray()).ToArray();
        var faces = input.Objects[0].Frames.Select(frame => frame.Faces.ToArray()).ToArray();
        var actual = Build(input);
        var expected = Legacy(Weldable());
        AssertAppearance(expected, actual);
        Assert.Equal(.0005f, actual.Meshes[0].Primitives[0].Vertices[0].Position.X);
        var firstSourceFrame = Assert.Single(actual.NativeStates, state => state.Kind == "awt.ase.appearance-frame" &&
            JsonNode.Parse(state.PayloadJson)!["frameIndex"]!.GetValue<int>() == 0);
        var originalBytes = firstSourceFrame.CopyRawContent();
        Assert.Equal(0f, BinaryPrimitives.ReadSingleLittleEndian(originalBytes));
        Assert.Equal(.001f, BinaryPrimitives.ReadSingleLittleEndian(originalBytes.AsSpan(3 * 12)));
        for (var index = 0; index < input.Objects[0].Frames.Count; index++)
        {
            Assert.Equal(positions[index], input.Objects[0].Frames[index].Vertices);
            Assert.Equal(normals[index], input.Objects[0].Frames[index].CornerNormals);
            Assert.Equal(faces[index], input.Objects[0].Frames[index].Faces);
        }
        input.Objects[0].Frames[0].Vertices[0] = new(100, 200, 300);
        input.Objects[0].Frames[1].Vertices[0] = new(-100, -200, -300);
        Assert.Equal(.0005f, actual.Meshes[0].Primitives[0].Vertices[0].Position.X);
        Assert.Equal(new Vector3(0, 2, 0), actual.Meshes[0].Primitives[0].MorphTargets[0].PositionDeltas[0]);
    }

    /// <summary>Filtered rig geometry and meshless helpers retain original node identities without becoming visible meshes.</summary>
    [Fact]
    public void RigAndEmptyNodesRetainOriginalOrderAndMetadata()
    {
        var transform = Matrix4x4.CreateTranslation(100, 200, 300);
        var input = Scene([
            Object("Bip01 head", [Square()], transform), Object("visible", [Square()], transform),
            Object("empty", [], transform), Object("biphair", [Square()], transform)]);
        var actual = Build(input);
        Assert.Equal(["Bip01 head", "visible", "empty", "biphair"], actual.Nodes.Select(node => node.Name));
        Assert.Equal([0, 1, 2, 3], actual.Scenes[0].RootNodeIndices);
        Assert.Equal([null, 0, null, null], actual.Nodes.Select(node => node.MeshIndex));
        Assert.Single(actual.Meshes);
        Assert.All(actual.Nodes, node => Assert.Equal(Matrix4x4.Identity, node.LocalTransform));
        for (var index = 0; index < actual.Nodes.Count; index++)
            Assert.Contains(actual.NativeStates, state => state.Target == new SceneElementRef(SceneElementKind.Node, index));
        var rigMetadata = JsonNode.Parse(Assert.Single(actual.NativeStates, state =>
            state.Target == new SceneElementRef(SceneElementKind.Node, 0) && state.Kind == "awt.ase.appearance-object").PayloadJson)!;
        Assert.Equal(100f, rigMetadata["referenceTransform"]![12]!.GetValue<float>());
        Assert.Equal("Bip01 head", rigMetadata["name"]!.GetValue<string>());
        Assert.Equal(transform, input.Objects[0].NodeTransform);
        Assert.Equal(Vector3.Zero, actual.Meshes[0].Primitives[0].Vertices[0].Position);
        SceneValidation.Validate(actual, TestContext.Current.CancellationToken);
    }

    /// <summary>Missing and zero rest normals retain the established output-up fallback and implicit material behavior.</summary>
    [Fact]
    public void MissingNormalsAndMaterialKeepExistingFallbackAppearance()
    {
        var first = Frame([Vector3.Zero, Vector3.UnitX, Vector3.UnitY], [new(0, 1, 2, 7)],
            normals: [Vector3.Zero, Vector3.Zero]);
        var input = Scene([new AseGeometryObject { Name = "bare", MaterialRef = -1, Frames = [first] }], []);
        var actual = Build(input);
        var expected = Legacy(Scene([new AseGeometryObject
        {
            Name = "bare", MaterialRef = -1, Frames = [Frame([Vector3.Zero, Vector3.UnitX, Vector3.UnitY],
                [new(0, 1, 2, 7)], normals: [Vector3.Zero, Vector3.Zero])]
        }], []));
        AssertAppearance(expected, actual);
        Assert.All(actual.Meshes[0].Primitives[0].Vertices, vertex => Assert.Equal(Vector3.UnitY, vertex.Normal));
        var material = Assert.Single(actual.Materials);
        Assert.Equal(Vector4.One, material.BaseColor);
        Assert.True(material.DoubleSided);
        Assert.True(material.Unlit);
        Assert.Equal(SceneAlphaMode.Opaque, material.AlphaMode);
    }

    /// <summary>Cancellation precedes welding and cannot mutate or publish caller-owned source frames.</summary>
    [Fact]
    public void CancellationLeavesOriginalSceneUntouched()
    {
        var input = Weldable();
        var original = input.Objects[0].Frames[0].Vertices.ToArray();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var failure = Assert.Throws<OperationCanceledException>(() =>
            AseModelAppearanceBuilder.Build(input, cancellationToken: cancellation.Token));
        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.Equal(original, input.Objects[0].Frames[0].Vertices);
    }

    /// <summary>Small later frames cannot bypass the working limit when every pose expands over a large rest topology.</summary>
    [Fact]
    public void RestTopologyAcrossAllPosesIsBudgetedBeforeExpansion()
    {
        var frames = new AseMeshFrame[256];
        frames[0] = Frame([Vector3.Zero, Vector3.UnitX, Vector3.UnitY],
            Enumerable.Repeat(new AseFace(0, 1, 2, 0), 10_000).ToArray());
        for (var index = 1; index < frames.Length; index++)
            frames[index] = Frame([Vector3.Zero, Vector3.UnitX, Vector3.UnitY], [], index * 160);
        var input = Scene([Object("large-expansion", frames)]);
        Assert.Throws<NotSupportedException>(() => Build(input));
        Assert.Equal(10_000, frames[0].Faces.Length);
        Assert.All(frames.Skip(1), frame => Assert.Empty(frame.Faces));
        Assert.Equal(Vector3.Zero, frames[0].Vertices[0]);
    }

    /// <summary>Compares actual vertex, material and deformation values instead of export syntax or labels alone.</summary>
    private static void AssertAppearance(ModelDocument expected, ModelDocument actual)
    {
        SceneValidation.Validate(actual, TestContext.Current.CancellationToken);
        Assert.Equal(expected.Meshes.Count, actual.Meshes.Count);
        Assert.Equal(expected.Materials.Count, actual.Materials.Count);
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
                Assert.Equal(left.MorphTargets.Count, right.MorphTargets.Count);
                for (var target = 0; target < left.MorphTargets.Count; target++)
                    Assert.Equal(left.MorphTargets[target].PositionDeltas, right.MorphTargets[target].PositionDeltas);
            }
        }
        for (var index = 0; index < expected.Materials.Count; index++)
        {
            var left = expected.Materials[index];
            var right = actual.Materials[index];
            Assert.Equal(left.BaseColor, right.BaseColor);
            Assert.Equal(left.AlphaMode, right.AlphaMode);
            Assert.Equal(left.DoubleSided, right.DoubleSided);
            Assert.Equal(left.Unlit, right.Unlit);
        }
    }

    /// <summary>Adapts an independently created mutable legacy fixture, keeping its welding separate from actual input.</summary>
    private static ModelDocument Legacy(AseScene scene, AseScene? donor = null)
    {
        var legacy = AseSceneBuilder.Build(scene, donor: donor);
        Assert.True(NativeModelPreviewAdmission.TryAdapt(legacy, out var result, out var reason,
            TestContext.Current.CancellationToken), reason);
        return result!;
    }

    /// <summary>Uses the test lifetime token with the direct production appearance builder.</summary>
    private static ModelDocument Build(AseScene scene, AseScene? donor = null) =>
        AseModelAppearanceBuilder.Build(scene, donor: donor, cancellationToken: TestContext.Current.CancellationToken);

    /// <summary>Creates an authored scene with explicit material and source identity.</summary>
    private static AseScene Scene(IReadOnlyList<AseGeometryObject> objects, IReadOnlyList<AseMaterial>? materials = null) => new()
    {
        Name = "model",
        SourceFile = "model.ASE",
        SourceIdentity = "fixture/model/occurrence-4",
        Objects = objects,
        Materials = materials ?? [new AseMaterial { Name = "surface", Diffuse = new(.2f, .4f, .6f), Transparency = .25f }]
    };

    /// <summary>Creates an original object; the reference transform must not be applied to world-space vertices again.</summary>
    private static AseGeometryObject Object(string name, IReadOnlyList<AseMeshFrame> frames, Matrix4x4? transform = null) => new()
    {
        Name = name,
        MaterialRef = 0,
        Frames = frames,
        NodeTransform = transform ?? Matrix4x4.Identity
    };

    /// <summary>Creates independently owned source frame arrays, with explicit portable UVs and authored corner directions.</summary>
    private static AseMeshFrame Frame(Vector3[] positions, AseFace[] faces, int tick = 0,
        Vector3[]? normals = null, Vector2[]? texCoords = null, AseTextureFace[]? texFaces = null) => new()
        {
            Vertices = positions,
            Faces = faces,
            TimeValue = tick,
            CornerNormals = normals ?? [],
            TexCoords = texCoords ?? [],
            TexFaces = texFaces ?? []
        };

    /// <summary>Supplies a two-triangle square with deliberately distinct authored normal directions.</summary>
    private static AseMeshFrame Square() => Frame(
        [Vector3.Zero, Vector3.UnitX, Vector3.UnitY, new(1, 1, 0)],
        [new(0, 1, 2, 0), new(1, 3, 2, 0)], normals: Enumerable.Repeat(Vector3.UnitX, 6).ToArray());

    /// <summary>Provides compatible point/face counts with either equal-area or rejected donor topology and distinctive UVs.</summary>
    private static AseScene Donor(bool adopt) => Scene([Object("surface", [Frame(
        [Vector3.Zero, Vector3.UnitX, Vector3.UnitY, new(1, 1, 0)],
        adopt ? [new(0, 1, 3, 0), new(0, 3, 2, 0)] : [new(0, 1, 2, 0), new(0, 1, 1, 0)],
        texCoords: [Vector2.Zero, new(.75f, .5f), Vector2.One, Vector2.UnitY],
        texFaces: [new(0, 1, 2), new(0, 2, 3)])])],
        [new AseMaterial { Name = "donor", Diffuse = new(.7f, .3f, .1f), Transparency = .25f }]);

    /// <summary>Authors a positive origin and a repeated key; metadata rates deliberately do not redefine the engine tick clock.</summary>
    private static AseScene Animated()
    {
        int[] ticks = [2400, 7200, 7200, 9600];
        var frames = ticks.Select((tick, frame) => Frame(
            [new(0, 0, frame), new(1, 0, frame), new(0, 1, frame)], [new(0, 1, 2, 0)], tick,
            normals: Enumerable.Repeat(Vector3.UnitZ, 3).ToArray())).ToArray();
        return new AseScene
        {
            Name = "animated",
            SourceFile = "animated.ASE",
            Objects = [Object("animated", frames)],
            Materials = [new AseMaterial { Name = "surface" }],
            FrameSpeed = 24,
            TicksPerFrame = 160
        };
    }

    /// <summary>Supplies nearby open-boundary identities whose established weld mean is observable in two frames.</summary>
    private static AseScene Weldable()
    {
        var frames = new AseMeshFrame[2];
        for (var frame = 0; frame < frames.Length; frame++)
        {
            var z = frame * 2f;
            frames[frame] = Frame([new(0, 0, z), new(1, 0, z), new(0, 1, z), new(.001f, 0, z),
                new(1, 0, z), new(0, 1, z)], [new(0, 1, 2, 0), new(3, 4, 5, 0)], frame * 4800,
                normals: Enumerable.Repeat(Vector3.UnitZ, 6).ToArray());
        }
        return Scene([Object("seam", frames)]);
    }
}
