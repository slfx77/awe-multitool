using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks AWE's typed sky and sprite adaptation without changing its established interchange behavior.</summary>
public sealed class ModelNativePresentationTests
{
    /// <summary>Exact node identities, nonuniform sprite scale and hierarchy survive; only ordinary world geometry frames the camera.</summary>
    [Fact]
    public void TypedPresentationPreservesNodesAndExcludesEffectSubtreesFromFraming()
    {
        var document = Fixture();
        Assert.True(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        Assert.Equal("fixture:world", scene.SourceIdentity);
        Assert.Equal(5, scene.Nodes.Count);
        Assert.All(scene.Nodes, static node => Assert.Equal("same", node.Name));
        Assert.Null(scene.Nodes[0].Presentation);
        Assert.True(scene.Nodes[1].Presentation!.IsSky);
        Assert.Equal(2, Assert.Single(scene.Nodes[1].Children));
        Assert.Null(scene.Nodes[2].Presentation);
        Assert.Equal(SceneBillboardMode.AxialY, scene.Nodes[3].Presentation!.Billboard);
        Assert.Equal(SceneBillboardMode.CameraPlane, scene.Nodes[4].Presentation!.Billboard);
        Assert.Equal(document.Nodes[3].Transform, scene.Nodes[3].LocalTransform);
        Assert.Equal(document.Nodes[4].LocalTrs!.Value.Scale, scene.Nodes[4].LocalTrs!.Value.Scale);
        Assert.Equal(document.Nodes[4].LocalTrs!.Value.Rotation, scene.Nodes[4].LocalTrs!.Value.Rotation);
        Assert.Equal(scene.Nodes[0].MeshIndex, scene.Nodes[3].MeshIndex);
        Assert.Equal(scene.Nodes[0].MeshIndex, scene.Nodes[4].MeshIndex);
        var bounds = NativeModelPreviewAdmission.Measure(scene, TestContext.Current.CancellationToken);
        Assert.Equal(Vector3.Zero, bounds.Minimum);
        Assert.Equal(new Vector3(2, 2, 0), bounds.Maximum);
    }

    /// <summary>Shared export retains the sky and billboard aliases required by existing browser consumers.</summary>
    [Fact]
    public void LegacyExportStillRetainsItsPresentationMetadata()
    {
        var document = Fixture();
        Assert.False(ModelNeutralSceneAdapter.TryAdapt(document, out _, out var reason, TestContext.Current.CancellationToken));
        Assert.Contains("exporter", reason);
        var (bytes, triangles) = GltfModelExporter.BuildGlbBytes(document);
        Assert.NotNull(bytes);
        Assert.Equal(4, triangles);
        var model = ModelRoot.ParseGLB(bytes);
        Assert.NotNull(model.Extras?["multitoolSceneSource"]);
        Assert.Contains(model.LogicalNodes, static node => node.Extras?["sky"]?.GetValue<bool>() == true);
        Assert.Contains(model.LogicalNodes, static node => node.Extras?["billboard"]?.GetValue<string>() == "axial");
        Assert.Contains(model.LogicalNodes, static node => node.Extras?["billboard"]?.GetValue<string>() == "spherical");
    }

    /// <summary>Unsupported billboard bases, animation and source effects produce a fallback reason before publication.</summary>
    /// <param name="restriction">The source behavior that cannot be preserved by the declared native policy.</param>
    [Theory]
    [InlineData("unknown")]
    [InlineData("flipbook")]
    [InlineData("shear")]
    [InlineData("reflection")]
    [InlineData("singular")]
    [InlineData("animation")]
    public void RestrictedPresentationDoesNotPublishASimplifiedScene(string restriction)
    {
        var document = Fixture();
        var original = document.Nodes[3];
        var transform = original.Transform;
        var mode = original.Billboard;
        ModelFlipbook? flipbook = null;
        switch (restriction)
        {
            case "unknown": mode = (ModelBillboard)99; break;
            case "flipbook": flipbook = new ModelFlipbook(1, 0, 2, 100); break;
            case "shear": transform.M12 = 0.5f; break;
            case "reflection": transform = Matrix4x4.CreateScale(-1, 1, 1); break;
            case "singular": transform = Matrix4x4.CreateScale(0, 1, 1); break;
            case "animation":
                var animation = new ModelSkeletalAnimation { Name = "changing sprite basis", Duration = 1 };
                var changedBasis = transform;
                changedBasis.M33 = 2;
                animation.MatrixTracks.Add(new ModelMatrixTrack(3, [0, 1], [transform, changedBasis], ModelKeyframeInterpolation.StepNext));
                document.SkeletalAnimations.Add(animation);
                break;
        }
        document.Nodes[3] = new ModelNode
        {
            Name = original.Name,
            MeshIndex = original.MeshIndex,
            Transform = transform,
            Billboard = mode,
            Flipbook = flipbook
        };
        Assert.False(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason,
            TestContext.Current.CancellationToken));
        Assert.Null(scene);
        Assert.False(string.IsNullOrWhiteSpace(reason));
    }

    /// <summary>Constant and translating OMT sprite matrices retain exact placement identity and face from the sampled pivot.</summary>
    /// <param name="distance">Zero keeps the formerly rejected constant track; a positive value moves its pivot.</param>
    [Theory]
    [InlineData(0f)]
    [InlineData(120f)]
    public void TranslationOnlyMatrixSpriteUsesSampledPivotWithoutChangingSource(float distance)
    {
        var token = TestContext.Current.CancellationToken;
        var document = Fixture();
        var originalNode = document.Nodes[3];
        var first = originalNode.Transform;
        var displacement = new Vector3(distance, distance * 0.25f, -distance * 2);
        var middle = first;
        middle.Translation += displacement * 0.5f;
        var last = first;
        last.Translation += displacement;
        float[] times = [0, 0.5f, 1];
        var originalTimes = times.ToArray();
        Matrix4x4[] matrices = [first, middle, last];
        var originalMatrices = matrices.ToArray();
        var animation = new ModelSkeletalAnimation { Name = "moving sprite", Duration = 1 };
        animation.MatrixTracks.Add(new ModelMatrixTrack(3, times, matrices, ModelKeyframeInterpolation.StepNext));
        document.SkeletalAnimations.Add(animation);

        Assert.True(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason, token), reason);
        Assert.Equal(document.SourceIdentity, scene.SourceIdentity);
        Assert.Equal(5, scene.Nodes.Count);
        Assert.All(scene.Nodes, static node => Assert.Equal("same", node.Name));
        Assert.Equal(document.Scenes[0].RootNodeIndices, scene.Scenes[0].RootNodeIndices);
        var track = Assert.Single(Assert.Single(scene.Animations).MatrixTracks);
        Assert.Equal(3, track.NodeIndex);
        Assert.Equal(SceneMatrixInterpolation.NextKey, track.Interpolation);
        Assert.Equal(times, track.Times);
        Assert.Equal(originalMatrices, track.Matrices);

        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
        var presentation = new ScenePresentationWorkspace(scene, scene.DefaultSceneIndex, token);
        var camera = NativeModelPreviewAdmission.Frame(NativeModelPreviewAdmission.Measure(scene, token), 1).CreateFrame(1, 1);
        var instance = Enumerable.Range(0, pose.Instances.Count).Single(index => pose.Instances[index].NodeIndex == 3);
        Assert.Equal(0, pose.Instances[instance].MeshIndex);
        Assert.Equal(0, pose.Instances[instance].PrimitiveIndex);
        Vector3[]? initialPresented = null;
        float[] samples = [0.25f, 0.75f, 0.25f];
        for (var sampleIndex = 0; sampleIndex < samples.Length; sampleIndex++)
        {
            var seconds = samples[sampleIndex];
            evaluator.EvaluateClip(pose, 0, seconds, token);
            var expectedPivot = first.Translation + displacement * (seconds < 0.5f ? 0.5f : 1);
            AssertNear(expectedPivot, pose.WorldMatrices.Span[3].Translation);
            var posedPositions = pose.GetWorldPositions(instance).ToArray();
            var posedWorld = pose.WorldMatrices.Span[3];
            presentation.Update(pose, camera, token);

            Assert.True(presentation.IsVisible(3));
            Assert.True(presentation.IsBillboard(3));
            Assert.False(presentation.IsSky(3));
            AssertNear(expectedPivot, presentation.GetWorldTransform(3).Translation);
            var yaw = (float)Math.Atan2((double)camera.Pose.Position.X - expectedPivot.X,
                (double)camera.Pose.Position.Z - expectedPivot.Z);
            var expectedWorld = Matrix4x4.CreateScale(2, 3, 1) * Matrix4x4.CreateRotationY(yaw) *
                Matrix4x4.CreateTranslation(expectedPivot);
            var correction = presentation.GetWorldCorrection(3);
            var presented = posedPositions.Select(point => Vector3.Transform(point, correction)).ToArray();
            var sourceVertices = document.Meshes[0].Primitives[0].Vertices;
            for (var vertex = 0; vertex < sourceVertices.Length; vertex++)
                AssertNear(Vector3.Transform(sourceVertices[vertex].Position, expectedWorld), presented[vertex]);

            Assert.Equal(posedWorld, pose.WorldMatrices.Span[3]);
            Assert.Equal(posedPositions, pose.GetWorldPositions(instance).ToArray());
            if (sampleIndex != 1)
            {
                if (initialPresented is null) initialPresented = presented;
                else Assert.Equal(initialPresented, presented);
            }
        }

        Assert.Same(originalNode, document.Nodes[3]);
        Assert.Equal(first, originalNode.Transform);
        Assert.Equal(originalMatrices, matrices);
        Assert.Equal(originalTimes, times);
        Assert.Equal(originalMatrices, track.Matrices);
        Assert.Equal(first, scene.Nodes[3].LocalTransform);
    }

    /// <summary>Compares translated Float32 geometry without confusing expected rounding with a changed pivot.</summary>
    /// <param name="expected">The independently computed world-space point.</param>
    /// <param name="actual">The shared evaluator or camera-corrected point.</param>
    private static void AssertNear(Vector3 expected, Vector3 actual) =>
        Assert.InRange(Vector3.Distance(expected, actual), 0, 0.002f);

    /// <summary>Inherited sky cannot silently detach a skinned mesh from its unmodified external joint palette.</summary>
    [Fact]
    public void SkinnedSkyDescendantRetainsExplicitFallback()
    {
        var document = Fixture();
        document.Nodes.Clear();
        document.Nodes.Add(new ModelNode { Name = "sky", Sky = true, ChildNodeIndices = { 1 } });
        document.Nodes.Add(new ModelNode { Name = "body", MeshIndex = 0, SkinIndex = 0 });
        document.Nodes.Add(new ModelNode { Name = "joint" });
        document.Scenes[0].RootNodeIndices.Clear();
        document.Scenes[0].RootNodeIndices.AddRange([0, 2]);
        document.Skins.Add(new ModelSkin
        {
            Name = "skin",
            JointNodeIndices = [2],
            InverseBindMatrices = [Matrix4x4.Identity],
            SkeletonRootNodeIndex = 2
        });
        var primitive = document.Meshes[0].Primitives[0];
        var binding = new ModelVertexSkin(Vector4.Zero, new Vector4(1, 0, 0, 0));
        document.Meshes[0].Primitives[0] = new ModelPrimitive
        {
            Name = primitive.Name,
            MaterialIndex = primitive.MaterialIndex,
            Vertices = primitive.Vertices,
            Indices = primitive.Indices,
            VertexSkin = [binding, binding, binding]
        };
        Assert.False(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason,
            TestContext.Current.CancellationToken));
        Assert.Null(scene);
        Assert.False(string.IsNullOrWhiteSpace(reason));
    }

    /// <summary>Selected sprites supply their own preview bounds; an unselected world mesh cannot admit sky-only content.</summary>
    /// <param name="selection">The selected camera-dependent roots; the ordinary mesh remains in the document but outside the scene.</param>
    /// <param name="admitted">Whether the selected roots include non-sky drawable effects.</param>
    [Theory]
    [InlineData("sky", false)]
    [InlineData("billboards", true)]
    [InlineData("both", true)]
    public void EffectOnlyScenesUseSelectedSpriteBoundsAndRetainSkyFallback(string selection, bool admitted)
    {
        var document = Fixture();
        document.Scenes[0].RootNodeIndices.Clear();
        if (selection is "sky" or "both") document.Scenes[0].RootNodeIndices.Add(1);
        if (selection is "billboards" or "both") document.Scenes[0].RootNodeIndices.AddRange([3, 4]);
        Assert.Equal(admitted, NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason,
            TestContext.Current.CancellationToken));
        if (!admitted)
        {
            Assert.Null(scene);
            Assert.Contains("framing", reason);
            return;
        }
        Assert.NotNull(scene);
        Assert.Null(reason);
        Assert.Equal(document.SourceIdentity, scene.SourceIdentity);
        Assert.Equal(document.Scenes[0].RootNodeIndices, scene.Scenes[0].RootNodeIndices);
        Assert.Equal(document.Nodes[3].Transform, scene.Nodes[3].LocalTransform);
        Assert.Equal(document.Nodes[4].Transform, scene.Nodes[4].LocalTransform);
        var bounds = NativeModelPreviewAdmission.Measure(scene, TestContext.Current.CancellationToken);
        Assert.True(bounds.Minimum.X < -4000);
        Assert.True(bounds.Maximum.X > 4000);
        Assert.InRange(bounds.Maximum.Y, 6, 10);
    }

    /// <summary>Builds one shared triangle with distinct world, inherited sky and camera-facing placements bearing identical labels.</summary>
    private static LegacyModelDocument Fixture()
    {
        var document = new LegacyModelDocument { Name = "world", SourceKind = ModelSourceKind.Omt, SourceIdentity = "fixture:world" };
        document.Materials.Add(new RenderMaterial { Name = "plain", Unlit = true });
        var mesh = new ModelMesh { Name = "triangle" };
        mesh.Primitives.Add(new ModelPrimitive
        {
            Name = "triangle",
            MaterialIndex = 0,
            Indices = [0, 1, 2],
            Vertices =
            [
                new ModelVertex(Vector3.Zero, Vector3.UnitZ, Vector4.One, Vector2.Zero),
                new ModelVertex(new Vector3(2, 0, 0), Vector3.UnitZ, Vector4.One, Vector2.UnitX),
                new ModelVertex(new Vector3(0, 2, 0), Vector3.UnitZ, Vector4.One, Vector2.UnitY)
            ]
        });
        document.Meshes.Add(mesh);
        document.Nodes.Add(new ModelNode { Name = "same", MeshIndex = 0 });
        document.Nodes.Add(new ModelNode
        {
            Name = "same",
            Sky = true,
            Transform = Matrix4x4.CreateTranslation(1000, 1000, 1000),
            ChildNodeIndices = { 2 }
        });
        document.Nodes.Add(new ModelNode { Name = "same", MeshIndex = 0 });
        document.Nodes.Add(new ModelNode
        {
            Name = "same",
            MeshIndex = 0,
            Billboard = ModelBillboard.Axial,
            Transform = Matrix4x4.CreateScale(2, 3, 1) * Matrix4x4.CreateTranslation(4000, 0, 0)
        });
        var rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.25f);
        var translation = new Vector3(-4000, 0, 0);
        document.Nodes.Add(new ModelNode
        {
            Name = "same",
            MeshIndex = 0,
            Billboard = ModelBillboard.Spherical,
            LocalTrs = new ModelTrs(translation, rotation, new Vector3(2, 3, 1)),
            Transform = Matrix4x4.CreateScale(2, 3, 1) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(translation)
        });
        document.Scenes.Add(new ModelScene { Name = "world", RootNodeIndices = { 0, 1, 3, 4 } });
        document.RecomputeTriangleCount();
        return document;
    }
}
