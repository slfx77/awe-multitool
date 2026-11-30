using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks native clip identity independently of the retained browser and CLI name-based export policy.</summary>
public sealed class SharedGltfClipIdentityExportTests
{
    private static readonly float[] SampleTimes = [0, .25f, .5f, 1, 0];

    /// <summary>Native files preserve same-name complete-skin clips while ordinary disk output keeps its merged channel behavior.</summary>
    [Fact]
    public void NativeCompleteSkinRetainsDistinctStandardClips()
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var source = DuplicateStandardClips(extended: true);
        var originals = source.SkeletalAnimations.ToArray();
        var tracks = originals.Select(static clip => Assert.Single(clip.Tracks)).ToArray();
        var values = tracks.Select(static track => track.Translations!.ToArray()).ToArray();
        Assert.True(ModelNeutralSceneAdapter.TryAdapt(source, out var direct, out var reason, token), reason);
        Assert.Equal(2, direct!.Animations.Count);
        AssertStandardPoses(source, direct, extended: true);

        var native = GltfModelExporter.BuildExportGlbBytes(source, token);
        var nativeGraph = ModelRoot.ParseGLB(Assert.IsType<byte[]>(native.GlbBytes));
        Assert.Equal(1, native.Triangles);
        Assert.Equal(2, nativeGraph.LogicalAnimations.Count);
        Assert.All(nativeGraph.LogicalAnimations, clip => Assert.Equal(originals[0].Name, clip.Name));
        Assert.NotNull(nativeGraph.LogicalMeshes[0].Primitives[0].GetVertexAccessor("JOINTS_1"));
        AssertStandardPoses(source, Reopen(source, native.GlbBytes!), extended: true);

        var saved = GltfModelExporter.Save(source, output.Root, "merged", token);
        var diskGraph = ModelRoot.ParseGLB(File.ReadAllBytes(saved.OutputPath!));
        Assert.Equal(1, saved.Triangles);
        var merged = Assert.Single(diskGraph.LogicalAnimations);
        var animatedNode = Assert.Single(diskGraph.LogicalNodes, static node => node.Name == "joint-5");
        Assert.Equal(new Vector3(0, 20, 0), merged.FindTranslationChannel(animatedNode)
            .GetTranslationSampler().CreateCurveSampler().GetPoint(.5f));
        Assert.NotNull(diskGraph.LogicalMeshes[0].Primitives[0].GetVertexAccessor("JOINTS_1"));
        for (var clip = 0; clip < originals.Length; clip++)
        {
            Assert.Same(originals[clip], source.SkeletalAnimations[clip]);
            Assert.Same(tracks[clip], Assert.Single(source.SkeletalAnimations[clip].Tracks));
            Assert.Equal(values[clip], tracks[clip].Translations);
        }
    }

    /// <summary>A warmed ordinary browser cache cannot collapse native clips even when the skin needs no additional attribute set.</summary>
    [Fact]
    public void OrdinarySkinSeparatesNativeFileFromMergedBrowserCache()
    {
        var token = TestContext.Current.CancellationToken;
        var source = DuplicateStandardClips(extended: false);
        var browserCalls = 0;
        var fileCalls = 0;
        var prepared = new ModelPreviewPreparation(source, 1, export: document =>
        {
            browserCalls++;
            return GltfModelExporter.BuildGlbBytes(document);
        }, exportForFile: (document, cancellationToken) =>
        {
            fileCalls++;
            return GltfModelExporter.BuildExportGlbBytes(document, cancellationToken);
        });
        var browser = prepared.GetGlb(token);
        var browserGraph = ModelRoot.ParseGLB(Assert.IsType<byte[]>(browser.Glb));
        Assert.Single(browserGraph.LogicalAnimations);
        Assert.Null(browserGraph.LogicalMeshes[0].Primitives[0].GetVertexAccessor("JOINTS_1"));
        var generated = prepared.GetExportGlb(token);
        var fileGraph = ModelRoot.ParseGLB(Assert.IsType<byte[]>(generated.Glb));
        Assert.Equal(2, fileGraph.LogicalAnimations.Count);
        Assert.Null(fileGraph.LogicalMeshes[0].Primitives[0].GetVertexAccessor("JOINTS_1"));
        Assert.NotSame(browser.Glb, generated.Glb);
        Assert.Same(browser.Glb, prepared.GetGlb(token).Glb);
        Assert.Same(generated.Glb, prepared.GetExportGlb(token).Glb);
        Assert.Equal(browser.Triangles, generated.Triangles);
        Assert.Equal(1, browserCalls);
        Assert.Equal(1, fileCalls);
        AssertStandardPoses(source, Reopen(source, generated.Glb!), extended: false);
        Assert.Equal(2, source.SkeletalAnimations.Count);
        Assert.Equal(source.SkeletalAnimations[0].Name, source.SkeletalAnimations[1].Name);
    }

    /// <summary>Indexed native matrix clips remain distinct; ambiguous name-based output fails without poisoning the native cache.</summary>
    /// <param name="extended">Whether the native file also carries bindings beyond the browser's four-slot limit.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MatrixNameCollisionPreservesNativeClipsAndLegacyFailure(bool extended)
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var source = SharedGltfExportTests.FullInfluenceSkin(ModelSourceKind.Granny2, 5, true);
        if (!extended) UseFourInfluences(source);
        var first = source.SkeletalAnimations[0];
        var firstTrack = Assert.Single(first.MatrixTracks);
        var second = new ModelSkeletalAnimation { Name = first.Name, Duration = 1 };
        second.MatrixTracks.Add(new ModelMatrixTrack(firstTrack.NodeIndex, [0, 1],
            [Matrix4x4.CreateTranslation(0, 16, 0), Matrix4x4.CreateTranslation(0, 24, 0)], ModelKeyframeInterpolation.Linear));
        source.SkeletalAnimations.Add(second);
        var secondTrack = Assert.Single(second.MatrixTracks);
        var firstMatrices = firstTrack.Matrices.ToArray();
        var secondMatrices = secondTrack.Matrices.ToArray();
        Assert.True(ModelNeutralSceneAdapter.TryAdapt(source, out var direct, out var reason, token), reason);
        Assert.Equal(2, direct!.Animations.Count);

        var prepared = new ModelPreviewPreparation(source, 1);
        var file = prepared.GetExportGlb(token);
        var graph = ModelRoot.ParseGLB(Assert.IsType<byte[]>(file.Glb));
        Assert.Equal(2, graph.Extras!["multitoolMatrixAnimations"]!["clips"]!.AsArray().Count);
        Assert.Null(graph.Extras?["aweMatrixAnimations"]);
        Assert.Equal(extended, graph.LogicalMeshes[0].Primitives[0].GetVertexAccessor("JOINTS_1") is not null);
        var reopened = Reopen(source, file.Glb!);
        Assert.Equal(2, reopened.Animations.Count);
        Assert.All(reopened.Animations, clip =>
        {
            Assert.Equal(first.Name, clip.Name);
            Assert.Single(clip.MatrixTracks);
        });
        var evaluator = new ScenePoseEvaluator(reopened, token);
        var pose = evaluator.CreateWorkspace(reopened.DefaultSceneIndex, token);
        foreach (var time in SampleTimes)
            for (var clip = 0; clip < 2; clip++)
            {
                evaluator.EvaluateClip(pose, clip, time, token);
                var expectedY = 0f;
                if (extended) expectedY = .5f * (clip == 0 ? 6 + 4 * time : 14 + 8 * time);
                AssertPoints(source, pose, expectedY);
            }

        Assert.Throws<InvalidDataException>(() => prepared.GetGlb(token));
        Assert.Throws<InvalidDataException>(() => GltfModelExporter.Save(source, output.Root, "ambiguous", token));
        Assert.False(Directory.Exists(output.Root));
        Assert.Same(file.Glb, prepared.GetExportGlb(token).Glb);
        Assert.Same(first, source.SkeletalAnimations[0]);
        Assert.Same(second, source.SkeletalAnimations[1]);
        Assert.Same(firstTrack, Assert.Single(first.MatrixTracks));
        Assert.Same(secondTrack, Assert.Single(second.MatrixTracks));
        Assert.Equal(firstMatrices, firstTrack.Matrices);
        Assert.Equal(secondMatrices, secondTrack.Matrices);
    }

    /// <summary>Creates two clips sharing their name and target but supplying independently observable motion.</summary>
    /// <param name="extended">Whether the moving joint is the fifth influence or an ordinary four-slot target.</param>
    /// <returns>A source with two independently indexed, identically named standard clips.</returns>
    private static LegacyModelDocument DuplicateStandardClips(bool extended)
    {
        var source = SharedGltfExportTests.FullInfluenceSkin(ModelSourceKind.Granny1, 5, false);
        var first = source.SkeletalAnimations[0];
        var target = extended ? 5 : 1;
        if (!extended)
        {
            UseFourInfluences(source);
            first.Tracks.Clear();
            first.Tracks.Add(new ModelBoneTrack(target, [0, 1], [Vector3.UnitY, new Vector3(0, 3, 0)], null, null));
        }
        var second = new ModelSkeletalAnimation { Name = first.Name, Duration = first.Duration };
        second.Tracks.Add(new ModelBoneTrack(target, [0, 1],
            extended ? [new Vector3(0, 16, 0), new Vector3(0, 24, 0)] : [new Vector3(0, 5, 0), new Vector3(0, 9, 0)],
            null, null));
        source.SkeletalAnimations.Add(second);
        return source;
    }

    /// <summary>Retains the fixture's authored four-slot projection as its complete source binding.</summary>
    /// <param name="source">The owned fixture whose complete influence extension is removed.</param>
    private static void UseFourInfluences(LegacyModelDocument source)
    {
        var original = source.Meshes[0].Primitives[0];
        source.Meshes[0].Primitives[0] = new ModelPrimitive
        {
            Name = original.Name,
            MaterialIndex = original.MaterialIndex,
            Vertices = original.Vertices,
            Indices = original.Indices,
            VertexSkin = original.VertexSkin!.Select(static binding => binding with { AllInfluences = null }).ToArray()
        };
    }

    /// <summary>Checks indexed clip selection at exact and between-key times using independently computed skin movement.</summary>
    /// <param name="source">Original vertex positions, never normalized by the expected-value calculation.</param>
    /// <param name="scene">The direct or reopened native scene.</param>
    /// <param name="extended">Whether the fifth or ordinary second joint supplies motion.</param>
    private static void AssertStandardPoses(LegacyModelDocument source, ModelDocument scene, bool extended)
    {
        var token = TestContext.Current.CancellationToken;
        Assert.Equal(2, scene.Animations.Count);
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
        Assert.Single(pose.Instances);
        foreach (var time in SampleTimes)
            for (var clip = 0; clip < 2; clip++)
            {
                evaluator.EvaluateClip(pose, clip, time, token);
                float expectedY;
                if (extended) expectedY = .5f * (clip == 0 ? 6 + 4 * time : 14 + 8 * time);
                else expectedY = .75f * (clip == 0 ? 2 * time : 4 + 4 * time);
                AssertPoints(source, pose, expectedY);
            }
    }

    /// <summary>Compares every native vertex against the source point plus the authored weighted translation.</summary>
    /// <param name="source">The source model with a single skinned primitive.</param>
    /// <param name="pose">The evaluated native workspace.</param>
    /// <param name="expectedY">The independently computed vertical skin displacement.</param>
    private static void AssertPoints(LegacyModelDocument source, ScenePoseWorkspace pose, float expectedY)
    {
        var positions = pose.GetWorldPositions(0).Span;
        var vertices = source.Meshes[0].Primitives[0].Vertices;
        Assert.Equal(vertices.Length, positions.Length);
        for (var vertex = 0; vertex < vertices.Length; vertex++)
        {
            var expected = vertices[vertex].Position + new Vector3(0, expectedY, 0);
            Assert.True(Vector3.Distance(expected, positions[vertex]) < .0001f,
                $"Expected vertex {vertex} at {expected}; received {positions[vertex]}.");
        }
    }

    /// <summary>Loads generated bytes through the production native importer without deriving expectations from export metadata.</summary>
    /// <param name="source">The source identity and display name.</param>
    /// <param name="bytes">The actual native file bytes.</param>
    /// <returns>The admitted native scene with retained indexed animation identities.</returns>
    private static ModelDocument Reopen(LegacyModelDocument source, byte[] bytes)
    {
        var prepared = ModelPreviewPreparation.FromGlb(bytes, source.Name, source.SourceIdentity, TestContext.Current.CancellationToken);
        Assert.Null(prepared.NativeUnsupportedReason);
        return Assert.IsType<ModelDocument>(prepared.SharedScene);
    }
}
