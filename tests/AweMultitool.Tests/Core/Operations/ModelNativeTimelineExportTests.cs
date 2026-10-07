// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Export;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks AWE's native timeline writer/import bridge using actual independent native clips.</summary>
public sealed class ModelNativeTimelineExportTests
{
    private static readonly int[] SelectedSourceIndices = [2, 0];
    private static readonly int[] SelectedOutputIndices = [1, 0];

    /// <summary>Final output identities preserve independent playback despite duplicate names and an omitted source clip.</summary>
    /// <returns>Completion after real publication, imported playback, raw reexport and conflicting-policy rejection.</returns>
    [Fact]
    public async Task NativeTimelineExportsReimportsAndPlaysTheSelectedOrdinaryClips()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var source = Scene(token);
        var timeline = new SceneAnimationTimeline(source, [new(2, .5f, loop: true), new(0, 1, loop: true)], token);
        var prepared = ModelPreviewPreparation.FromTimeline(timeline, 1, token);

        var result = await AweOperations.ExportModelAsync(new ModelExportRequest(prepared, directory.Root, "native"), token);

        Assert.Equal(ModelItemOutcome.Converted, Assert.IsType<ModelWriteResult>(result.WriteResult).Outcome);
        Assert.Equal(2, result.Triangles);
        Assert.Same(timeline, prepared.AnimationTimeline);
        var bytes = await File.ReadAllBytesAsync(result.OutputPath!, token);
        var graph = ModelRoot.ParseGLB(bytes);
        Assert.Equal(2, graph.LogicalAnimations.Count);
        var policy = Assert.IsType<JsonObject>(graph.Extras?["multitoolAnimationTimeline"]);
        Assert.Equal(SelectedSourceIndices, policy["clips"]!.AsArray().Select(row => row!["sourceClipIndex"]!.GetValue<int>()));
        Assert.Equal(SelectedOutputIndices, policy["clips"]!.AsArray().Select(row => row!["animationIndex"]!.GetValue<int>()));
        var imported = ModelPreviewPreparation.FromGlb(bytes, "imported", "fixture:native-timeline.glb", token);
        Assert.Null(imported.NativeUnsupportedReason);
        var restored = Assert.IsType<SceneAnimationTimeline>(imported.AnimationTimeline);
        Assert.Same(imported.SharedScene, restored.Document);
        Assert.Equal(new[] { (1, (float?).5f, true, 1f), (0, (float?)1f, true, 1f) },
            restored.Clips.Select(clip => (clip.ClipIndex, clip.IntervalEndSeconds, clip.Loop, clip.Weight)));
        Assert.All(restored.Document.Animations, clip => Assert.Empty(clip.MatrixTracks));
        Assert.Equal(3, source.Animations.Count);
        Assert.Equal("source event", Assert.Single(source.Animations[1].Events).Text);
        Assert.NotNull(source.Animations[2].MatrixTracks[0].Granny2Srt);
        AssertPlayback(timeline, restored, token);

        var copied = await AweOperations.ExportModelAsync(new ModelExportRequest(imported, directory.Root, "copy"), token);
        Assert.Null(copied.WriteResult);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(copied.OutputPath!, token));

        graph.Extras!["aweAnimationTimeline"] = JsonNode.Parse("""{"version":1,"clips":[]}""");
        using var conflicting = new MemoryStream();
        graph.WriteGLB(conflicting);
        Assert.Throws<InvalidDataException>(() => ModelPreviewPreparation.FromGlb(conflicting.ToArray(),
            "conflicting", "fixture:conflicting.glb", token));
    }

    /// <summary>Unsupported native weights remain a writer refusal and cannot replace an existing successful output.</summary>
    /// <returns>Completion after the original bytes, selection and output inventory remain intact.</returns>
    [Fact]
    public async Task PartialNativeSelectionPreservesExistingOutput()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "native.glb");
        byte[] original = [9, 4, 6];
        await File.WriteAllBytesAsync(path, original, token);
        var timeline = new SceneAnimationTimeline(Scene(token), [new(0, 1, weight: .5f)], token);
        var prepared = ModelPreviewPreparation.FromTimeline(timeline, 1, token);

        await Assert.ThrowsAsync<NotSupportedException>(() => AweOperations.ExportModelAsync(
            new ModelExportRequest(prepared, directory.Root, "native"), token));

        Assert.Same(timeline, prepared.AnimationTimeline);
        Assert.Equal(original, await File.ReadAllBytesAsync(path, token));
        Assert.Single(Directory.GetFiles(directory.Root));
    }

    /// <summary>Compares both actual deformed triangles at independent loop times using each document's own evaluator.</summary>
    /// <param name="source">The retained native source timeline.</param>
    /// <param name="imported">The lowered ordinary timeline using final output clip indices.</param>
    /// <param name="token">The test lifetime passed through every sample.</param>
    private static void AssertPlayback(SceneAnimationTimeline source, SceneAnimationTimeline imported, CancellationToken token)
    {
        var before = new ScenePoseEvaluator(source.Document, token);
        var after = new ScenePoseEvaluator(imported.Document, token);
        var sourcePose = before.CreateWorkspace(0, token);
        var importedPose = after.CreateWorkspace(0, token);
        var sourceLayers = new SceneAnimationLayer[source.Clips.Count];
        var importedLayers = new SceneAnimationLayer[imported.Clips.Count];
        foreach (var seconds in new[] { 0, .125, .75, 1.375 })
        {
            source.Sample(seconds, sourceLayers, token);
            imported.Sample(seconds, importedLayers, token);
            before.EvaluateLayers(sourcePose, sourceLayers, seconds, token);
            after.EvaluateLayers(importedPose, importedLayers, seconds, token);
            Assert.Equal(2, sourcePose.Instances.Count);
            Assert.Equal(2, importedPose.Instances.Count);
            for (var instance = 0; instance < sourcePose.Instances.Count; instance++)
            {
                var name = source.Document.Nodes[sourcePose.Instances[instance].NodeIndex].Name;
                var counterpart = Enumerable.Range(0, importedPose.Instances.Count).Single(index =>
                    imported.Document.Nodes[importedPose.Instances[index].NodeIndex].Name == name);
                var expected = sourcePose.GetWorldPositions(instance).Span;
                var actual = importedPose.GetWorldPositions(counterpart).Span;
                Assert.Equal(expected.Length, actual.Length);
                for (var vertex = 0; vertex < expected.Length; vertex++)
                    Assert.InRange(Vector3.Distance(expected[vertex], actual[vertex]), 0, .0005f);
            }
        }
    }

    /// <summary>Builds two independently drawn native roots with a deliberately omitted, duplicate-named middle clip.</summary>
    /// <param name="token">Cancellation forwarded to the immutable native curve construction.</param>
    /// <returns>A small AWE prepared scene using its existing normalized coordinate convention.</returns>
    private static ModelDocument Scene(CancellationToken token)
    {
        var frame = new SceneGranny2Frame(SceneGrannySrt.Identity, SceneGranny2TransformComponents.Translation,
            SceneGranny2Precision.Pc53);
        var primitive = new ScenePrimitive("triangle",
            [new SceneVertex(Vector3.Zero, Vector3.UnitZ, Vector4.One, Vector2.Zero),
                new SceneVertex(Vector3.UnitX, Vector3.UnitZ, Vector4.One, Vector2.Zero),
                new SceneVertex(Vector3.UnitY, Vector3.UnitZ, Vector4.One, Vector2.Zero)], [0, 1, 2]);
        return new ModelDocument("AWE-test", "native timeline", [new SceneDefinition("scene", [0, 1])],
            [new SceneNode("left", frame, [2]), new SceneNode("right", frame, [3]),
                new SceneNode("left mesh", Matrix4x4.Identity, meshIndex: 0),
                new SceneNode("right mesh", Matrix4x4.Identity, meshIndex: 0)], [new SceneMesh("mesh", [primitive])],
            animations: [Clip(0, .003f, token),
                new SceneAnimation("same", [], durationSeconds: 1, events: [new SceneAnimationEvent(0, "source event")]),
                Clip(1, .005f, token)]);
    }

    /// <summary>Retains a real native linear translation rather than substituting ordinary glTF channels in the source.</summary>
    /// <param name="node">The exact independently owned native root.</param><param name="distance">Its authored X translation.</param>
    /// <param name="token">Cancellation during curve qualification.</param><returns>A one-second native clip.</returns>
    private static SceneAnimation Clip(int node, float distance, CancellationToken token) =>
        new("same", [], matrixTracks: [new SceneMatrixTrack(node, new SceneGranny2SrtCurve(SceneGrannySrt.Identity,
            new SceneGrannyCurve(1, 3, [0, 1], [0, 0, 0, distance, 0, 0]), null, null,
            SceneGranny2Precision.Pc53, SceneGranny2Precision.Pc24, token))], durationSeconds: 1);
}
