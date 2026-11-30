using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Documents;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks the actual Granny binding decoder and common adapter against explicit deformation expectations.</summary>
public sealed class ModelNeutralSceneAdapterTests
{
    private static readonly float[] ClipTimes = [0, 2];
    private static readonly float[] MatrixTimes = [-1, 1, 1];
    private static readonly int[] OrderedSceneRoots = [0, 1];

    /// <summary>Selected native roots remain separate while existing export still includes the ordered union of all scenes.</summary>
    [Fact]
    public void SelectedNativeSceneDoesNotChangeExportUnion()
    {
        var token = TestContext.Current.CancellationToken;
        var document = new LegacyModelDocument { Name = "scenes", SourceKind = ModelSourceKind.Granny2 };
        document.Materials.Add(new RenderMaterial { Name = "plain", Unlit = true });
        document.Meshes.Add(Mesh());
        document.Nodes.Add(new ModelNode { Name = "same", MeshIndex = 0, Transform = Matrix4x4.CreateTranslation(-4, 0, 0) });
        document.Nodes.Add(new ModelNode { Name = "same", MeshIndex = 0, Transform = Matrix4x4.CreateTranslation(4, 0, 0) });
        document.Scenes.Add(new ModelScene { Name = "empty" });
        foreach (var index in new[] { 0, 1 })
        {
            var definition = new ModelScene { Name = "duplicate" };
            definition.RootNodeIndices.Add(index);
            document.Scenes.Add(definition);
        }

        Assert.False(ModelNeutralSceneAdapter.TryAdaptForNative(document, out var empty, out var reason, token));
        Assert.Null(empty);
        Assert.Contains("geometry", reason, StringComparison.Ordinal);
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForNative(document, 2, out var native, out reason, token), reason);
        Assert.Equal(3, native.Scenes.Count);
        Assert.Equal(0, native.DefaultSceneIndex);
        var selected = NativeModelPreviewAdmission.Measure(native, 2, token);
        Assert.Equal(new Vector3(4, 0, 0), selected.Minimum);
        Assert.Equal(new Vector3(5, 1, 0), selected.Maximum);

        Assert.True(ModelNeutralSceneAdapter.TryAdaptForExport(document, out var exported, out reason, token), reason);
        var union = Assert.Single(exported.Scenes);
        Assert.Equal(OrderedSceneRoots, union.RootNodeIndices);
        var bounds = NativeModelPreviewAdmission.Measure(exported, token);
        Assert.Equal(new Vector3(-4, 0, 0), bounds.Minimum);
        Assert.Equal(new Vector3(5, 1, 0), bounds.Maximum);
        Assert.Equal(3, document.Scenes.Count);
        Assert.Empty(document.Scenes[0].RootNodeIndices);
        Assert.Equal(0, Assert.Single(native.Scenes[1].RootNodeIndices));
        Assert.Equal(1, Assert.Single(native.Scenes[2].RootNodeIndices));

        document.Scenes.Clear();
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForNative(document, 0, out var implicitScene, out reason, token), reason);
        Assert.Equal(OrderedSceneRoots, Assert.Single(implicitScene.Scenes).RootNodeIndices);
        Assert.False(ModelNeutralSceneAdapter.TryAdaptForNative(document, 1, out _, out reason, token));
        Assert.Contains("scene index", reason, StringComparison.Ordinal);
        Assert.Throws<OperationCanceledException>(() => ModelNeutralSceneAdapter.TryAdaptForNative(document, 0,
            out _, out _, new CancellationToken(canceled: true)));
    }

    /// <summary>Content warnings survive native conversion without disabling the existing skeletal playback path.</summary>
    [Fact]
    public void ContentWarningsRetainAnimationAndAreSnapshotted()
    {
        var document = Skinned(new ModelVertexSkin(Vector4.Zero, new Vector4(1, 0, 0, 0)));
        var warning = new SceneDiagnostic("fixture.texture.unavailable", DocumentText.Raw("Missing source texture"));
        document.Diagnostics.Add(warning);

        Assert.True(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        Assert.Same(warning, Assert.Single(scene.Diagnostics));
        Assert.Single(scene.Skins);
        Assert.Single(scene.Animations);
        document.Diagnostics.Clear();
        Assert.Same(warning, Assert.Single(scene.Diagnostics));
        document.NativePreviewLimitations.Add("unsupported deformation");
        Assert.False(NativeModelPreviewAdmission.TryAdapt(document, out _, out reason,
            TestContext.Current.CancellationToken));
        Assert.Contains("unsupported deformation", reason);
    }

    /// <summary>A real five-joint binding retains all influence, hierarchy and clip timing while legacy slots remain unchanged.</summary>
    [Fact]
    public void GrannyBindingRetainsAllInfluencesAndSharedAbsoluteDeformation()
    {
        var payload = new byte[12 + 4 + 5 * 8];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, 1);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4), 4);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(8), 5);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(12), 5);
        for (var joint = 0; joint < 5; joint++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(16 + joint * 8), (uint)joint);
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(20 + joint * 8), 1);
        }
        var binding = Assert.Single(GrnModelBuilder.ParseSkin(new GrannyRecord
        {
            Tag = 0xca5e0702,
            Payload = payload,
            DescendantCount = 0
        }, 1, 5, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(5, binding.AllInfluences!.Count);
        Assert.Equal(new Vector4(0, 1, 2, 3), binding.Joints);
        Assert.Equal(new Vector4(0.25f), binding.Weights);
        var document = Skinned(binding);
        Assert.True(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        Assert.Equal("Granny1", scene.SourceFormat);
        Assert.Equal("fixture:model", scene.SourceIdentity);
        Assert.Equal("fixture:animation", JsonNode.Parse(scene.ExtrasJson!)!["aweAnimationSource"]!.GetValue<string>());
        var influences = Assert.Single(Assert.Single(scene.Meshes).Primitives).SkinInfluences!;
        Assert.Equal(5, influences.InfluencesPerVertex);
        Assert.All(influences.Weights, static weight => Assert.Equal(0.2f, weight));
        Assert.Equal(2, Assert.Single(scene.Animations).DurationSeconds);
        Assert.Equal(ClipTimes, Assert.Single(scene.Animations[0].TransformTracks).Times);
        var evaluator = new ScenePoseEvaluator(scene, TestContext.Current.CancellationToken);
        var pose = evaluator.CreateWorkspace(0, 1024 * 1024, TestContext.Current.CancellationToken);
        evaluator.EvaluateRest(pose, TestContext.Current.CancellationToken);
        Assert.InRange(Math.Abs(pose.GetWorldPositions(0).Span[0].X - 13), 0, 0.00001f);
        evaluator.EvaluateClip(pose, 0, 1, TestContext.Current.CancellationToken);
        Assert.InRange(Math.Abs(pose.GetWorldPositions(0).Span[0].X - 13.4f), 0, 0.00001f);
        evaluator.EvaluateClip(pose, 0, 0, TestContext.Current.CancellationToken);
        Assert.InRange(Math.Abs(pose.GetWorldPositions(0).Span[0].X - 13), 0, 0.00001f);
        document.Skins[0].InverseBindMatrices[0] = Matrix4x4.CreateTranslation(999, 0, 0);
        Assert.Equal(Matrix4x4.Identity, scene.Skins[0].InverseBindMatrices[0]);
        Assert.False(AseNeutralSceneAdapter.TryAdapt(document, out _, out _, TestContext.Current.CancellationToken));
    }

    /// <summary>Repeated palette indices add their full contribution instead of creating unsupported duplicate influences.</summary>
    [Fact]
    public void RepeatedInfluencesMergeWithoutDiscardingWeight()
    {
        ModelVertexInfluence[] complete = [new(0, 0.25f), new(0, 0.25f), new(1, 0.5f)];
        var document = Skinned(new ModelVertexSkin(Vector4.Zero, new Vector4(1, 0, 0, 0))
        {
            AllInfluences = complete
        });
        Assert.True(ModelNeutralSceneAdapter.TryAdapt(document, out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        var influences = scene.Meshes[0].Primitives[0].SkinInfluences!;
        Assert.Equal(2, influences.InfluencesPerVertex);
        Assert.All(influences.Weights, static weight => Assert.Equal(0.5f, weight));
        complete[0] = new ModelVertexInfluence(4, 1);
        Assert.Equal(0, influences.JointIndices[0]);
        var evaluator = new ScenePoseEvaluator(scene, TestContext.Current.CancellationToken);
        var pose = evaluator.CreateWorkspace(0, 1024 * 1024, TestContext.Current.CancellationToken);
        evaluator.EvaluateRest(pose, TestContext.Current.CancellationToken);
        Assert.InRange(Math.Abs(pose.GetWorldPositions(0).Span[0].X - 11.5f), 0, 0.00001f);
    }

    /// <summary>Granny matrix channels retain shear, signed/repeated knots and their exact next-knot endpoint convention.</summary>
    /// <param name="sourcePolicy">The existing game model's declared matrix interpolation.</param>
    /// <param name="expectedPolicy">The matching shared matrix policy.</param>
    /// <param name="shearAtZero">Expected shear at absolute zero before the repeated final knot.</param>
    [Theory]
    [InlineData(ModelKeyframeInterpolation.StepNext, SceneMatrixInterpolation.NextKey, 0.5f)]
    [InlineData(ModelKeyframeInterpolation.Linear, SceneMatrixInterpolation.LinearExtrapolatedEnd, 0.35f)]
    public void GrannyMatrixTimingAndTrsHierarchyArePreserved(ModelKeyframeInterpolation sourcePolicy,
        SceneMatrixInterpolation expectedPolicy, float shearAtZero)
    {
        var document = new LegacyModelDocument { Name = "matrix", SourceKind = ModelSourceKind.Granny2 };
        document.Materials.Add(new RenderMaterial { Name = "plain", Unlit = true });
        document.Meshes.Add(Mesh());
        var trs = new ModelTrs(new Vector3(2, 0, 0), Quaternion.Identity, Vector3.One);
        var parent = new ModelNode { Name = "same", LocalTrs = trs, Transform = Matrix4x4.CreateTranslation(trs.Translation) };
        parent.ChildNodeIndices.Add(1);
        document.Nodes.Add(parent);
        document.Nodes.Add(new ModelNode { Name = "same", MeshIndex = 0 });
        var definition = new ModelScene { Name = "matrix" };
        definition.RootNodeIndices.Add(0);
        document.Scenes.Add(definition);
        var clip = new ModelSkeletalAnimation { Name = "clip", Duration = 3 };
        clip.Tracks.Add(new ModelBoneTrack(0, ClipTimes,
            [new Vector3(2, 0, 0), new Vector3(4, 0, 0)], null, null));
        clip.MatrixTracks.Add(new ModelMatrixTrack(1, MatrixTimes,
            [Shear(0.2f), Shear(0.5f), Shear(1)], sourcePolicy));
        document.SkeletalAnimations.Add(clip);
        Assert.True(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        var matrixTrack = Assert.Single(Assert.Single(scene.Animations).MatrixTracks);
        Assert.Equal(expectedPolicy, matrixTrack.Interpolation);
        Assert.Equal(MatrixTimes, matrixTrack.Times);
        Assert.Equal(3, scene.Animations[0].DurationSeconds);
        Assert.NotNull(scene.Nodes[0].LocalTrs);
        Assert.Null(scene.Nodes[1].LocalTrs);
        var evaluator = new ScenePoseEvaluator(scene, TestContext.Current.CancellationToken);
        var pose = evaluator.CreateWorkspace(0, 1024 * 1024, TestContext.Current.CancellationToken);
        evaluator.EvaluateClip(pose, 0, 0, TestContext.Current.CancellationToken);
        Assert.InRange(Math.Abs(pose.GetWorldPositions(0).Span[2].X - (2 + shearAtZero)), 0, 0.00001f);
        evaluator.EvaluateClip(pose, 0, 2, TestContext.Current.CancellationToken);
        var terminalShear = sourcePolicy == ModelKeyframeInterpolation.StepNext ? 1 : 0.5f;
        Assert.InRange(Math.Abs(pose.GetWorldPositions(0).Span[2].X - (4 + terminalShear)), 0, 0.00001f);
    }

    /// <summary>Unsupported source extensions and malformed unweighted vertices are not presented as simplified native scenes.</summary>
    [Fact]
    public void UnsupportedExtensionsAndMissingWeightsRemainExplicit()
    {
        var document = Skinned(default);
        Assert.Throws<InvalidDataException>(() => ModelNeutralSceneAdapter.TryAdapt(document, out _, out _,
            TestContext.Current.CancellationToken));
        document.NativePreviewLimitations.Add("unrepresented source curve");
        Assert.False(ModelNeutralSceneAdapter.TryAdapt(document, out var missing, out var reason,
            TestContext.Current.CancellationToken));
        Assert.Null(missing);
        Assert.Contains("unrepresented source curve", reason);
        document.NativePreviewLimitations.Clear();
        document.Nodes.Add(new ModelNode { Name = "sky", Sky = true });
        Assert.False(ModelNeutralSceneAdapter.TryAdapt(document, out _, out reason, TestContext.Current.CancellationToken));
        Assert.Contains("sky", reason);
        Assert.Throws<OperationCanceledException>(() => ModelNeutralSceneAdapter.TryAdapt(document, out _, out _,
            new CancellationToken(canceled: true)));
    }

    /// <summary>Creates five exact joint placements, a shared translated parent and an independently placed skinned mesh.</summary>
    /// <param name="binding">The binding repeated for each triangle vertex.</param>
    /// <returns>A complete unlit Granny model whose first vertex has an analytically known deformation.</returns>
    private static LegacyModelDocument Skinned(ModelVertexSkin binding)
    {
        var document = new LegacyModelDocument
        {
            Name = "skin",
            SourceKind = ModelSourceKind.Granny1,
            SourceIdentity = "fixture:model",
            AnimationSourceIdentity = "fixture:animation"
        };
        document.Materials.Add(new RenderMaterial { Name = "plain", Unlit = true });
        document.Meshes.Add(Mesh(binding));
        for (var joint = 0; joint < 5; joint++)
        {
            var translation = new Vector3(joint + 1, 0, 0);
            document.Nodes.Add(new ModelNode
            {
                Name = "same",
                Transform = Matrix4x4.CreateTranslation(translation),
                LocalTrs = new ModelTrs(translation, Quaternion.Identity, Vector3.One)
            });
        }
        document.Nodes.Add(new ModelNode { Name = "mesh", MeshIndex = 0, SkinIndex = 0, Transform = Matrix4x4.CreateTranslation(999, 0, 0) });
        var root = new ModelNode { Name = "root", Transform = Matrix4x4.CreateTranslation(10, 0, 0) };
        root.ChildNodeIndices.AddRange([0, 1, 2, 3, 4, 5]);
        document.Nodes.Add(root);
        document.Skins.Add(new ModelSkin
        {
            Name = "skin",
            JointNodeIndices = [0, 1, 2, 3, 4],
            SkeletonRootNodeIndex = 6,
            InverseBindMatrices = [Matrix4x4.Identity, Matrix4x4.Identity, Matrix4x4.Identity, Matrix4x4.Identity, Matrix4x4.Identity]
        });
        var definition = new ModelScene { Name = "skin" };
        definition.RootNodeIndices.Add(6);
        document.Scenes.Add(definition);
        var clip = new ModelSkeletalAnimation { Name = "clip", Duration = 2 };
        clip.Tracks.Add(new ModelBoneTrack(0, ClipTimes, [Vector3.UnitX, new Vector3(5, 0, 0)], null, null));
        document.SkeletalAnimations.Add(clip);
        return document;
    }

    /// <summary>Creates a nondegenerate triangle with optional repeated skin bindings.</summary>
    /// <param name="binding">The explicit binding, or null for rigid matrix-animation tests.</param>
    /// <returns>A single-primitive reusable mesh.</returns>
    private static ModelMesh Mesh(ModelVertexSkin? binding = null)
    {
        var mesh = new ModelMesh { Name = "mesh" };
        mesh.Primitives.Add(new ModelPrimitive
        {
            Name = "triangle",
            MaterialIndex = 0,
            Indices = [0, 1, 2],
            Vertices =
            [
                new ModelVertex(Vector3.Zero, Vector3.UnitZ, Vector4.One, Vector2.Zero),
                new ModelVertex(Vector3.UnitX, Vector3.UnitZ, Vector4.One, Vector2.UnitX),
                new ModelVertex(Vector3.UnitY, Vector3.UnitZ, Vector4.One, Vector2.UnitY)
            ],
            VertexSkin = binding is { } skin ? new[] { skin, skin, skin } : null
        });
        return mesh;
    }

    /// <summary>Creates an affine shear that changes X in proportion to the source Y coordinate.</summary>
    /// <param name="amount">The authored off-diagonal component.</param>
    /// <returns>A raw matrix unsuitable for silent diagonal-scale reduction.</returns>
    private static Matrix4x4 Shear(float amount)
    {
        var matrix = Matrix4x4.Identity;
        matrix.M21 = amount;
        return matrix;
    }
}
