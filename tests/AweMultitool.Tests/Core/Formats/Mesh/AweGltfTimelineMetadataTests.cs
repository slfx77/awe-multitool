// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Conversion;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Media.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks retained simultaneous clip policy against actual Shared graphs and encoded AWE output.</summary>
public sealed class AweGltfTimelineMetadataTests
{
    /// <summary>Duplicate labels never merge clips, and matrix-only selections retain their source identity without a standard index.</summary>
    [Fact]
    public void SourceOrderMapsDuplicateNamesAndMatrixOnlyClips()
    {
        var timeline = Timeline();
        var graph = SceneGltfBuilder.Build(timeline.Document, GltfExportIntent.Viewer, TestContext.Current.CancellationToken).Model;
        Assert.Equal(2, graph.LogicalAnimations.Count);
        Assert.All(graph.LogicalAnimations, animation => Assert.Equal("same", animation.Name));
        var original = graph.Extras!.DeepClone();

        AweGltfTimelineMetadata.Apply(graph, timeline, TestContext.Current.CancellationToken);

        AssertTimeline(graph);
        Assert.True(JsonNode.DeepEquals(original["source"], graph.Extras!["source"]));
        Assert.True(JsonNode.DeepEquals(original["multitoolSceneSource"], graph.Extras!["multitoolSceneSource"]));
        Assert.True(JsonNode.DeepEquals(original["multitoolMatrixAnimations"], graph.Extras!["multitoolMatrixAnimations"]));
        Assert.Null(original["aweAnimationTimeline"]);
    }

    /// <summary>A graph with a changed standard clip count cannot receive a guessed name-based timeline mapping.</summary>
    [Fact]
    public void MismatchedAnimationCountLeavesGraphMetadataUnchanged()
    {
        var timeline = Timeline();
        var graph = SceneGltfBuilder.Build(timeline.Document, GltfExportIntent.Viewer, TestContext.Current.CancellationToken).Model;
        graph.CreateAnimation("same");
        var original = graph.Extras;

        Assert.Throws<InvalidDataException>(() => AweGltfTimelineMetadata.Apply(graph, timeline, TestContext.Current.CancellationToken));

        Assert.Same(original, graph.Extras);
        Assert.Null(graph.Extras!["aweAnimationTimeline"]);
    }

    /// <summary>Authored metadata cannot be replaced when it already occupies the reserved AWE timeline key.</summary>
    [Fact]
    public void ReservedTimelineCollisionLeavesAuthoredValueUnchanged()
    {
        var timeline = Timeline();
        var graph = SceneGltfBuilder.Build(timeline.Document, GltfExportIntent.Viewer, TestContext.Current.CancellationToken).Model;
        graph.Extras!["aweAnimationTimeline"] = new JsonObject { ["authored"] = true };
        var original = graph.Extras;

        Assert.Throws<InvalidDataException>(() => AweGltfTimelineMetadata.Apply(graph, timeline, TestContext.Current.CancellationToken));

        Assert.Same(original, graph.Extras);
        Assert.True(graph.Extras!["aweAnimationTimeline"]!["authored"]!.GetValue<bool>());
    }

    /// <summary>Pre-cancellation retains the original token and never publishes partial metadata.</summary>
    [Fact]
    public void CancellationLeavesOriginalExtrasUnchanged()
    {
        var timeline = Timeline();
        var graph = SceneGltfBuilder.Build(timeline.Document, GltfExportIntent.Viewer, TestContext.Current.CancellationToken).Model;
        var original = graph.Extras;
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var failure = Assert.Throws<OperationCanceledException>(() => AweGltfTimelineMetadata.Apply(graph, timeline, cancellation.Token));

        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.Same(original, graph.Extras);
        Assert.Null(graph.Extras!["aweAnimationTimeline"]);
    }

    /// <summary>The actual deferred preparation retains timeline metadata in one shared browser/file GLB cache.</summary>
    /// <param name="fileFirst">Whether the file consumer requests encoding before the compatibility preview.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PreparedTimelineSurvivesGlbEncodingAndCacheOrder(bool fileFirst)
    {
        var token = TestContext.Current.CancellationToken;
        var timeline = Timeline();
        var preparation = ModelPreviewPreparation.FromTimeline(timeline, 1, token);
        Assert.Same(timeline.Document, preparation.SharedScene);
        var first = fileFirst ? preparation.GetExportGlb(token) : preparation.GetGlb(token);
        var second = fileFirst ? preparation.GetGlb(token) : preparation.GetExportGlb(token);

        Assert.Equal(1, first.Triangles);
        Assert.Equal(1, second.Triangles);
        Assert.Same(first.Glb, second.Glb);
        AssertTimeline(ModelRoot.ParseGLB(Assert.IsType<byte[]>(first.Glb)));
    }

    /// <summary>Checks exact selection order, nullable mappings and independently chosen intervals and weights.</summary>
    /// <param name="graph">The real Shared graph or encoded-and-reopened output.</param>
    private static void AssertTimeline(ModelRoot graph)
    {
        var timeline = graph.Extras!["aweAnimationTimeline"]!;
        Assert.Equal(1, timeline["version"]!.GetValue<int>());
        var clips = timeline["clips"]!.AsArray();
        Assert.Equal(3, clips.Count);
        Assert.Equal(2, clips[0]!["sourceClipIndex"]!.GetValue<int>());
        Assert.Equal(1, clips[0]!["animationIndex"]!.GetValue<int>());
        Assert.Null(clips[0]!["intervalEndSeconds"]);
        Assert.False(clips[0]!["loop"]!.GetValue<bool>());
        Assert.Equal(0.25f, clips[0]!["weight"]!.GetValue<float>());
        Assert.Equal(0, clips[1]!["sourceClipIndex"]!.GetValue<int>());
        Assert.Equal(0, clips[1]!["animationIndex"]!.GetValue<int>());
        Assert.Equal(2.5f, clips[1]!["intervalEndSeconds"]!.GetValue<float>());
        Assert.True(clips[1]!["loop"]!.GetValue<bool>());
        Assert.Equal(0.75f, clips[1]!["weight"]!.GetValue<float>());
        Assert.Equal(1, clips[2]!["sourceClipIndex"]!.GetValue<int>());
        Assert.Null(clips[2]!["animationIndex"]);
        Assert.Equal(0f, clips[2]!["intervalEndSeconds"]!.GetValue<float>());
        Assert.False(clips[2]!["loop"]!.GetValue<bool>());
        Assert.Equal(1f, clips[2]!["weight"]!.GetValue<float>());
    }

    /// <summary>Creates one drawable source with same-named transform, matrix-only and morph clips in known original order.</summary>
    /// <returns>A non-source-ordered selection proving that timeline order and output animation order remain independent.</returns>
    private static SceneAnimationTimeline Timeline()
    {
        var primitive = new ScenePrimitive("triangle",
            [new SceneVertex(Vector3.Zero, Vector3.UnitZ, Vector4.One, Vector2.Zero),
             new SceneVertex(Vector3.UnitX, Vector3.UnitZ, Vector4.One, Vector2.Zero),
             new SceneVertex(Vector3.UnitY, Vector3.UnitZ, Vector4.One, Vector2.Zero)], [0, 1, 2],
            morphTargets: [new SceneMorphTarget("move", [Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ])]);
        SceneAnimation[] animations =
        [
            new("same", [], transformTracks: [new SceneTransformTrack(0, SceneTransformProperty.Translation,
                [0, 1], [0, 0, 0, 1, 0, 0])]),
            new("same", [], matrixTracks: [new SceneMatrixTrack(0, [0, 1],
                [Matrix4x4.Identity, Matrix4x4.CreateTranslation(0, 1, 0)], SceneMatrixInterpolation.LinearClamped)]),
            new("same", [new SceneMorphTrack(0, 1, [0, 1], [0, 1])])
        ];
        var document = new ModelDocument("AWE-test", "timeline", [new SceneDefinition("scene", [0])],
            [new SceneNode("node", new SceneTrs(Vector3.Zero, Quaternion.Identity, Vector3.One), meshIndex: 0)],
            [new SceneMesh("mesh", [primitive])], animations: animations, extrasJson: """{"source":{"retained":true}}""");
        return new SceneAnimationTimeline(document,
            [new SceneAnimationTimelineClip(2, null, weight: 0.25f),
             new SceneAnimationTimelineClip(0, 2.5f, loop: true, weight: 0.75f),
             new SceneAnimationTimelineClip(1, 0)], TestContext.Current.CancellationToken);
    }
}
