using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks current Generic skinned exports against frozen output from the retired application writer.</summary>
public sealed class SharedGltfSkinnedRetirementTests
{
    private static readonly float[] SampleTimes = [0, .5f, 1];

    /// <summary>Fractional and invalid legacy slots retain truncation, palette clamping and repeated-joint merging.</summary>
    /// <param name="disk">Whether to compare staged files instead of browser GLBs.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FourSlotIndicesRetainLegacyProjection(bool disk)
    {
        var source = Fixture();
        var primitive = source.Meshes[0].Primitives[0];
        var binding = new ModelVertexSkin(new Vector4(-1, 99, 1.9f, 0), new Vector4(.125f, .25f, .125f, .5f));
        source.Meshes[0].Primitives[0] = new ModelPrimitive
        {
            Name = primitive.Name,
            MaterialIndex = 0,
            Vertices = primitive.Vertices,
            Indices = primitive.Indices,
            VertexSkin = [binding, binding, binding]
        };
        var graph = CompareBaseline(source, disk);
        var exported = Assert.Single(Assert.Single(graph.LogicalMeshes).Primitives);
        Assert.All(exported.GetVertexAccessor("JOINTS_0").AsVector4Array(), static value => Assert.Equal(new Vector4(0, 1, 0, 0), value));
        Assert.All(exported.GetVertexAccessor("WEIGHTS_0").AsVector4Array(), static value => Assert.Equal(new Vector4(.875f, .125f, 0, 0), value));
        Assert.Equal(binding, source.Meshes[0].Primitives[0].VertexSkin![0]);
    }

    /// <summary>An out-of-range skin reference still exports its mesh as an ordinary rigid attachment.</summary>
    /// <param name="disk">Whether to compare staged files instead of browser GLBs.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InvalidSkinReferenceUsesRigidFallback(bool disk)
    {
        var source = Fixture();
        source.Nodes[2] = new ModelNode { Name = "mesh", MeshIndex = 0, SkinIndex = 999 };
        var graph = CompareBaseline(source, disk);
        var node = Assert.Single(graph.LogicalNodes, static node => node.Mesh is not null);
        Assert.Null(node.Skin);
        Assert.Null(Assert.Single(node.Mesh!.Primitives).GetVertexAccessor("JOINTS_0"));
        Assert.Equal(999, source.Nodes[2].SkinIndex);
    }

    /// <summary>An excluded palette joint removes only its skinned attachment while a reachable rigid sibling still exports.</summary>
    /// <param name="disk">Whether to compare staged files instead of browser GLBs.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingJointSkipsOnlyTheAffectedAttachment(bool disk)
    {
        var source = Fixture();
        source.Nodes[0].ChildNodeIndices.Remove(1);
        source.Nodes.Add(new ModelNode { Name = "survivor", MeshIndex = 0 });
        source.Nodes[0].ChildNodeIndices.Add(3);
        var graph = CompareBaseline(source, disk);
        var node = Assert.Single(graph.LogicalNodes, static node => node.Mesh is not null);
        Assert.Equal("survivor", node.Name);
        Assert.Null(node.Skin);
        Assert.Empty(graph.LogicalAnimations);
        Assert.Equal(1, source.Skins[0].JointNodeIndices[1]);
    }

    /// <summary>Absent or unreachable standard targets never inspect their malformed key arrays.</summary>
    /// <param name="disk">Whether to compare staged files instead of browser GLBs.</param>
    /// <param name="target">An unreachable existing node or an absent node index.</param>
    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 3)]
    [InlineData(false, 999)]
    [InlineData(true, 999)]
    public void UnexportedTrackTargetsIgnoreMalformedKeys(bool disk, int target)
    {
        var source = Fixture();
        source.Nodes.Add(new ModelNode { Name = "unreachable" });
        source.SkeletalAnimations[0].Tracks.Add(new ModelBoneTrack(target, [float.NaN, -1],
            [new Vector3(float.NaN), new Vector3(float.PositiveInfinity)], null, null));
        var graph = CompareBaseline(source, disk);
        Assert.Single(Assert.Single(graph.LogicalAnimations).Channels);
        Assert.Equal(2, source.SkeletalAnimations[0].Tracks.Count);
    }

    /// <summary>Each component uses its paired prefix and ignores nonfinite or negative surplus timestamps.</summary>
    /// <param name="disk">Whether to compare staged files instead of browser GLBs.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnpairedTimestampTailDoesNotChangeSuccessfulOutput(bool disk)
    {
        var source = Fixture();
        source.SkeletalAnimations[0].Tracks[0] = new ModelBoneTrack(1, [0, 1, float.NaN, -1],
            [Vector3.Zero, 2 * Vector3.UnitY], null, null);
        var graph = CompareBaseline(source, disk);
        var keys = Assert.Single(Assert.Single(graph.LogicalAnimations).Channels).GetTranslationSampler().GetLinearKeys().ToArray();
        Assert.Equal(2, keys.Length);
        Assert.Equal(0, keys[0].Key);
        Assert.Equal(1, keys[1].Key);
        Assert.True(float.IsNaN(source.SkeletalAnimations[0].Tracks[0].Times[2]));
    }

    /// <summary>Standard-only durations were determined by emitted keys; empty clips did not appear in the file.</summary>
    /// <param name="disk">Whether to compare staged files instead of browser GLBs.</param>
    /// <param name="duration">An ignored negative, nonfinite or longer-than-keys source duration.</param>
    [Theory]
    [InlineData(false, -1f)]
    [InlineData(true, -1f)]
    [InlineData(false, float.NaN)]
    [InlineData(true, float.NaN)]
    [InlineData(false, 9f)]
    [InlineData(true, 9f)]
    public void StandardDurationsAndEmptyClipsKeepLegacyPolicy(bool disk, float duration)
    {
        var source = Fixture();
        source.SkeletalAnimations[0].Duration = duration;
        source.SkeletalAnimations.Add(new ModelSkeletalAnimation { Name = "unused", Duration = float.NaN });
        var graph = CompareBaseline(source, disk);
        Assert.Equal("move", Assert.Single(graph.LogicalAnimations).Name);
        Assert.Equal(duration, source.SkeletalAnimations[0].Duration);
        Assert.Equal(2, source.SkeletalAnimations.Count);
    }

    /// <summary>No reachable geometry returns no bytes or path before validating an unusable matrix target.</summary>
    /// <param name="disk">Whether to exercise staged Save instead of browser preparation.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EmptyOutputPrecedesMatrixValidation(bool disk)
    {
        var source = Fixture();
        source.Scenes[0].RootNodeIndices.Clear();
        var clip = new ModelSkeletalAnimation { Name = "bad matrix", Duration = float.NaN };
        clip.MatrixTracks.Add(new ModelMatrixTrack(999, [float.NaN], [Matrix4x4.Identity], ModelKeyframeInterpolation.StepNext));
        source.SkeletalAnimations.Add(clip);
        if (disk)
        {
            using var output = new ModelExportTestDirectory();
            var result = GltfModelExporter.Save(source, output.Root, "empty", TestContext.Current.CancellationToken);
            Assert.Null(result.OutputPath);
            Assert.Equal(0, result.Triangles);
            Assert.False(Directory.Exists(output.Root));
        }
        else
        {
            var result = GltfModelExporter.BuildBrowserGlbBytes(source, TestContext.Current.CancellationToken);
            Assert.Null(result.GlbBytes);
            Assert.Equal(0, result.Triangles);
        }
        Assert.Equal(999, clip.MatrixTracks[0].NodeIndex);
    }

    /// <summary>Creates one Generic skinned triangle with a two-joint palette and observable linear joint motion.</summary>
    /// <returns>An owned fixture whose node indices are root zero, joint one and mesh two.</returns>
    private static LegacyModelDocument Fixture()
    {
        var source = new LegacyModelDocument
        {
            Name = "generic skin",
            SourceKind = ModelSourceKind.Generic,
            SourceIdentity = "fixture:generic-skinned-retirement"
        };
        source.Materials.Add(new RenderMaterial { Name = "plain", Unlit = true });
        var binding = new ModelVertexSkin(new Vector4(0, 1, 0, 0), new Vector4(.25f, .75f, 0, 0));
        var mesh = new ModelMesh { Name = "triangle" };
        mesh.Primitives.Add(new ModelPrimitive
        {
            Name = "triangle",
            MaterialIndex = 0,
            Indices = [0, 1, 2],
            Vertices = [new(Vector3.Zero, Vector3.UnitZ, Vector4.One, Vector2.Zero),
                new(Vector3.UnitX, Vector3.UnitZ, Vector4.One, Vector2.UnitX),
                new(Vector3.UnitY, Vector3.UnitZ, Vector4.One, Vector2.UnitY)],
            VertexSkin = [binding, binding, binding]
        });
        source.Meshes.Add(mesh);
        source.Nodes.Add(new ModelNode { Name = "root", LocalTrs = new ModelTrs(Vector3.Zero, Quaternion.Identity, Vector3.One) });
        source.Nodes.Add(new ModelNode { Name = "joint", LocalTrs = new ModelTrs(Vector3.Zero, Quaternion.Identity, Vector3.One) });
        source.Nodes.Add(new ModelNode { Name = "mesh", MeshIndex = 0, SkinIndex = 0 });
        source.Nodes[0].ChildNodeIndices.AddRange([1, 2]);
        source.Skins.Add(new ModelSkin
        {
            Name = "skin",
            JointNodeIndices = [0, 1],
            InverseBindMatrices = [Matrix4x4.Identity, Matrix4x4.Identity],
            SkeletonRootNodeIndex = 0
        });
        var scene = new ModelScene { Name = "scene" };
        scene.RootNodeIndices.Add(0);
        source.Scenes.Add(scene);
        var clip = new ModelSkeletalAnimation { Name = "move", Duration = 1 };
        clip.Tracks.Add(new ModelBoneTrack(1, [0, 1], [Vector3.Zero, 2 * Vector3.UnitY], null, null));
        source.SkeletalAnimations.Add(clip);
        return source;
    }

    /// <summary>Compares current Generic output with frozen independent legacy bytes across both production routes.</summary>
    /// <param name="source">The unchanged fixture whose complete contents identify the frozen baseline.</param>
    /// <param name="disk">Whether to use staged Save rather than browser output.</param>
    /// <returns>The actual graph after checking geometry, weights, animation and sampled positions.</returns>
    private static ModelRoot CompareBaseline(LegacyModelDocument source, bool disk)
    {
        var expectedBytes = LegacyGltfBaseline.Read(source, disk);
        var actualBytes = Export(source, disk);
        var expected = ModelRoot.ParseGLB(expectedBytes);
        var actual = ModelRoot.ParseGLB(actualBytes);
        Assert.NotNull(actual.Extras?["multitoolSceneSource"]);
        var expectedNodes = expected.LogicalNodes.Where(static node => node.Mesh is not null).ToArray();
        var actualNodes = actual.LogicalNodes.Where(static node => node.Mesh is not null).ToArray();
        Assert.Equal(expectedNodes.Select(static node => node.Name), actualNodes.Select(static node => node.Name));
        for (var index = 0; index < expectedNodes.Length; index++)
        {
            Assert.Equal(expectedNodes[index].Skin is null, actualNodes[index].Skin is null);
            var before = Assert.Single(expectedNodes[index].Mesh!.Primitives);
            var after = Assert.Single(actualNodes[index].Mesh!.Primitives);
            Assert.Equal(before.GetVertexAccessor("POSITION").AsVector3Array(), after.GetVertexAccessor("POSITION").AsVector3Array());
            Assert.Equal(before.MorphTargetsCount, after.MorphTargetsCount);
            if (expectedNodes[index].Skin is null) continue;
            Assert.Equal(before.GetVertexAccessor("JOINTS_0").AsVector4Array(), after.GetVertexAccessor("JOINTS_0").AsVector4Array());
            Assert.Equal(before.GetVertexAccessor("WEIGHTS_0").AsVector4Array(), after.GetVertexAccessor("WEIGHTS_0").AsVector4Array());
        }
        Assert.Equal(expected.LogicalAnimations.Select(static clip => clip.Name), actual.LogicalAnimations.Select(static clip => clip.Name));
        for (var index = 0; index < expected.LogicalAnimations.Count; index++)
        {
            var before = expected.LogicalAnimations[index];
            var after = actual.LogicalAnimations[index];
            Assert.Equal(before.Channels.Count, after.Channels.Count);
            foreach (var channel in before.Channels)
            {
                var node = Assert.Single(actual.LogicalNodes, node => node.Name == channel.TargetNode.Name);
                var expectedKeys = channel.GetTranslationSampler().GetLinearKeys().ToArray();
                var actualKeys = after.FindTranslationChannel(node).GetTranslationSampler().GetLinearKeys().ToArray();
                Assert.Equal(expectedKeys, actualKeys);
            }
        }
        AssertPoses(expectedBytes, actualBytes);
        return actual;
    }

    /// <summary>Reads encoded production output without a test-side graph writer.</summary>
    /// <param name="source">The stable Generic fixture.</param>
    /// <param name="disk">Whether the output is published to a staged destination.</param>
    /// <returns>The actual nonempty GLB.</returns>
    private static byte[] Export(LegacyModelDocument source, bool disk)
    {
        if (!disk) return Assert.IsType<byte[]>(GltfModelExporter.BuildBrowserGlbBytes(source,
            TestContext.Current.CancellationToken).GlbBytes);
        using var output = new ModelExportTestDirectory();
        var result = GltfModelExporter.Save(source, output.Root, "generic-skin", TestContext.Current.CancellationToken);
        return File.ReadAllBytes(Assert.IsType<string>(result.OutputPath));
    }

    /// <summary>Reopens actual files and compares derived durations and every deformed vertex with the frozen old writer.</summary>
    /// <param name="expectedBytes">The captured legacy GLB.</param>
    /// <param name="actualBytes">Current production output.</param>
    private static void AssertPoses(byte[] expectedBytes, byte[] actualBytes)
    {
        var token = TestContext.Current.CancellationToken;
        var expected = Assert.IsType<ModelDocument>(ModelPreviewPreparation.FromGlb(expectedBytes, "baseline", null, token).SharedScene);
        var actual = Assert.IsType<ModelDocument>(ModelPreviewPreparation.FromGlb(actualBytes, "current", null, token).SharedScene);
        Assert.Equal(expected.Animations.Select(static clip => clip.DurationSeconds), actual.Animations.Select(static clip => clip.DurationSeconds));
        var before = new ScenePoseEvaluator(expected, token);
        var after = new ScenePoseEvaluator(actual, token);
        var left = before.CreateWorkspace(expected.DefaultSceneIndex, token);
        var right = after.CreateWorkspace(actual.DefaultSceneIndex, token);
        Assert.Equal(left.Instances.Count, right.Instances.Count);
        foreach (var time in SampleTimes)
        {
            if (expected.Animations.Count == 0) { before.EvaluateRest(left, token); after.EvaluateRest(right, token); }
            else { before.EvaluateClip(left, 0, time, token); after.EvaluateClip(right, 0, time, token); }
            for (var instance = 0; instance < left.Instances.Count; instance++)
            {
                var expectedPositions = left.GetWorldPositions(instance).Span;
                var actualPositions = right.GetWorldPositions(instance).Span;
                Assert.Equal(expectedPositions.Length, actualPositions.Length);
                for (var vertex = 0; vertex < expectedPositions.Length; vertex++)
                    Assert.True(Vector3.Distance(expectedPositions[vertex], actualPositions[vertex]) < .0001f);
            }
        }
    }
}
