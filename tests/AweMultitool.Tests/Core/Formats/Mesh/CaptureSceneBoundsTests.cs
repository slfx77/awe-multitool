using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Protects the retained viewer's capture composition at the normalized scene boundary.</summary>
public sealed class CaptureSceneBoundsTests
{
    /// <summary>Framing transforms a local box, including corners not occupied by a triangle vertex.</summary>
    [Fact]
    public void RigidFramingTransformsTheLocalBoxInsteadOfMeasuringTransformedVertices()
    {
        var document = Fixture(ModelSourceKind.Ase,
            Primitive([Vector3.Zero, new Vector3(2, 0, 0), Vector3.UnitY]), Shear());
        var (bounds, pose, _) = Prepare(document);
        Assert.Equal(new Vector3(2, 3, 0), bounds.Measure(pose, Token)!.Maximum);
        Assert.Equal(new Vector3(2, 2, 0), ScenePoseBounds.Measure(pose, Token)!.Maximum);
    }

    /// <summary>Capture uses the vertex domain emitted by each retained GLB writer.</summary>
    /// <param name="sourceKind">The adapter-owned source family.</param>
    /// <param name="maximum">Expected rightmost coordinate after the source's GLB vertex policy.</param>
    [Theory]
    [InlineData(ModelSourceKind.Ase, 20)]
    [InlineData(ModelSourceKind.Omt, 1)]
    [InlineData(ModelSourceKind.Granny2, 1)]
    public void UnreferencedVerticesFollowTheSourcesExistingGlbWriter(ModelSourceKind sourceKind, float maximum)
    {
        var primitive = Primitive([Vector3.Zero, Vector3.UnitX, Vector3.UnitY, new Vector3(20, 0, 0)]);
        var (bounds, pose, _) = Prepare(Fixture(sourceKind, primitive));
        Assert.Equal(maximum, bounds.Measure(pose, Token)!.Maximum.X);
    }

    /// <summary>ASE captures retain the loader's symmetric maximum-target envelope at every sampled pose.</summary>
    [Fact]
    public void MorphEnvelopeUsesMaximumAbsoluteDisplacementAndDoesNotFollowCurrentWeights()
    {
        var primitive = new ModelPrimitive
        {
            Name = "morph",
            MaterialIndex = 0,
            Indices = [0, 1, 2],
            Vertices = Vertices([Vector3.Zero, Vector3.UnitX, Vector3.UnitY]),
            MorphTargets =
            [
                [new Vector3(3, -2, 0), Vector3.Zero, Vector3.Zero],
                [new Vector3(-5, 1, 0), Vector3.Zero, Vector3.Zero]
            ]
        };
        var document = Fixture(ModelSourceKind.Ase, primitive);
        document.Meshes[0].FrameTimes = [0, 1, 2];
        var (bounds, pose, evaluator) = Prepare(document);
        var rest = bounds.Measure(pose, Token)!;
        Assert.Equal(new Vector3(-5, -2, 0), rest.Minimum);
        Assert.Equal(new Vector3(6, 3, 0), rest.Maximum);
        evaluator.EvaluateClip(pose, 0, 1, Token);
        var animated = bounds.Measure(pose, Token)!;
        Assert.Equal(rest.Minimum, animated.Minimum);
        Assert.Equal(rest.Maximum, animated.Maximum);
        Assert.NotEqual(animated.Maximum, ScenePoseBounds.Measure(pose, Token)!.Maximum);
    }

    /// <summary>Legacy material grouping happens before box transformation; shared ASE primitives remain separate.</summary>
    /// <param name="sourceKind">The family selecting the existing GLB writer.</param>
    /// <param name="secondMaterial">The second primitive's material identity.</param>
    /// <param name="maximumY">The expected transformed box's highest point.</param>
    [Theory]
    [InlineData(ModelSourceKind.Omt, 0, 8)]
    [InlineData(ModelSourceKind.Omt, 1, 5)]
    [InlineData(ModelSourceKind.Ase, 0, 5)]
    public void LocalBoxesRespectTheExistingPrimitiveGrouping(ModelSourceKind sourceKind, int secondMaterial, float maximumY)
    {
        var document = Fixture(sourceKind,
            Primitive([new Vector3(0, 3, 0), new Vector3(1, 3, 0), new Vector3(0, 4, 0)]), Shear());
        document.Materials.Add(new RenderMaterial { Name = "second", Unlit = true });
        document.Meshes[0].Primitives.Add(Primitive(
            [new Vector3(3, 0, 0), new Vector3(4, 0, 0), new Vector3(3, 1, 0)], secondMaterial));
        var (bounds, pose, _) = Prepare(document);
        Assert.Equal(maximumY, bounds.Measure(pose, Token)!.Maximum.Y);
    }

    /// <summary>The retained Granny writer emits skin meshes at identity and drops unreferenced vertices.</summary>
    [Fact]
    public void SkinnedFramingMeasuresThePoseWithoutReapplyingItsMeshNodeTransform()
    {
        var primitive = new ModelPrimitive
        {
            Name = "skin",
            MaterialIndex = 0,
            Indices = [0, 1, 2],
            Vertices = Vertices([Vector3.Zero, Vector3.UnitX, Vector3.UnitY, new Vector3(100, 0, 0)]),
            VertexSkin = Enumerable.Repeat(new ModelVertexSkin(Vector4.Zero, new Vector4(1, 0, 0, 0)), 4).ToArray()
        };
        var document = Fixture(ModelSourceKind.Granny2, primitive);
        document.Nodes[0] = new ModelNode
        {
            Name = "mesh",
            MeshIndex = 0,
            SkinIndex = 0,
            Transform = Shear() * Matrix4x4.CreateTranslation(1000, 0, 0)
        };
        document.Nodes.Add(new ModelNode { Name = "joint", Transform = Matrix4x4.CreateTranslation(5, 0, 0) });
        document.Scenes[0].RootNodeIndices.Add(1);
        document.Skins.Add(new ModelSkin { Name = "skin", JointNodeIndices = [1], InverseBindMatrices = [Matrix4x4.Identity] });
        var (bounds, pose, _) = Prepare(document);
        var measured = bounds.Measure(pose, Token)!;
        Assert.Equal(new Vector3(5, 0, 0), measured.Minimum);
        Assert.Equal(new Vector3(6, 1, 0), measured.Maximum);
    }

    /// <summary>Supplies cancellation belonging to this test invocation.</summary>
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Creates the exact adapter and pose used by native capture.</summary>
    /// <param name="document">A minimal source document retaining its exporter family.</param>
    /// <returns>The capture policy, sampled rest pose and its evaluator for subsequent animation.</returns>
    private static (CaptureSceneBounds Bounds, ScenePoseWorkspace Pose, ScenePoseEvaluator Evaluator) Prepare(LegacyModelDocument document)
    {
        Assert.True(NativeCaptureAdmission.TryAdapt(document, out var scene, out var reason, Token), reason);
        var evaluator = new ScenePoseEvaluator(scene, Token);
        var pose = evaluator.CreateWorkspace(0, 1024 * 1024, Token);
        evaluator.EvaluateRest(pose, Token);
        return (new CaptureSceneBounds(scene, 0, Token), pose, evaluator);
    }

    /// <summary>Creates one source scene with one material and one rigid draw instance.</summary>
    /// <param name="sourceKind">The family whose GLB construction must remain compatible.</param>
    /// <param name="primitive">The source vertex and target domain.</param>
    /// <param name="transform">The optional node transform; identity by default.</param>
    /// <returns>A document eligible for native capture.</returns>
    private static LegacyModelDocument Fixture(ModelSourceKind sourceKind, ModelPrimitive primitive, Matrix4x4? transform = null)
    {
        var document = new LegacyModelDocument { Name = "capture bounds", SourceKind = sourceKind };
        document.Materials.Add(new RenderMaterial { Name = "surface", Unlit = true });
        var mesh = new ModelMesh { Name = "mesh" };
        mesh.Primitives.Add(primitive);
        document.Meshes.Add(mesh);
        document.Nodes.Add(new ModelNode { Name = "mesh", MeshIndex = 0, Transform = transform ?? Matrix4x4.Identity });
        document.Scenes.Add(new ModelScene { Name = "scene", RootNodeIndices = { 0 } });
        return document;
    }

    /// <summary>Creates one triangle while permitting extra unreferenced positions.</summary>
    /// <param name="positions">At least three source positions, in original order.</param>
    /// <param name="material">The material identity used by legacy primitive grouping.</param>
    /// <returns>A normal-complete triangle primitive.</returns>
    private static ModelPrimitive Primitive(Vector3[] positions, int material = 0) => new()
    {
        Name = "triangle",
        MaterialIndex = material,
        Indices = [0, 1, 2],
        Vertices = Vertices(positions)
    };

    /// <summary>Adds finite viewer attributes without changing position order.</summary>
    /// <param name="positions">The test's source positions.</param>
    /// <returns>Unlit vertices accepted by the native adapter.</returns>
    private static ModelVertex[] Vertices(Vector3[] positions) => positions.Select(static position =>
        new ModelVertex(position, Vector3.UnitZ, Vector4.One, Vector2.Zero)).ToArray();

    /// <summary>Maps (x,y,z) to (x,x+y,z), exposing local-box versus vertex-bound differences.</summary>
    /// <returns>A finite affine shear that preserves source geometry.</returns>
    private static Matrix4x4 Shear()
    {
        var transform = Matrix4x4.Identity;
        transform.M12 = 1;
        return transform;
    }
}
