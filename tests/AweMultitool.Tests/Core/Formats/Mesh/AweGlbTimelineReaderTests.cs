// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks explicit timeline readback without substituting all clips or binding repeated labels.</summary>
public sealed class AweGlbTimelineReaderTests
{
    private const string Row = """{"sourceClipIndex":0,"animationIndex":0,"intervalEndSeconds":2,"loop":true,"weight":0.75}""";
    private const string Policy = """{"version":1,"clips":[""" + Row + "]}";

    /// <summary>Actual prepared GLB import preserves selected order, native-only identities and independent capture policy.</summary>
    [Fact]
    public void TimelineSurvivesPreparationExportImportAndCapture()
    {
        var token = TestContext.Current.CancellationToken;
        var scene = Scene();
        var expected = new SceneAnimationTimeline(scene,
            [new(3, 2.5f, loop: true, weight: .75f), new(2, null, weight: .25f), new(1, 0)], token);
        var prepared = ModelPreviewPreparation.FromTimeline(expected, 1, token);
        var bytes = Assert.IsType<byte[]>(prepared.GetExportGlb(token).Glb);
        var original = (byte[])bytes.Clone();

        var imported = ModelPreviewPreparation.FromGlb(bytes, "readback", "fixture:timeline", token);

        Assert.Null(imported.NativeUnsupportedReason);
        var restored = Assert.IsType<ModelDocument>(imported.SharedScene);
        Assert.Equal(4, restored.Animations.Count);
        Assert.All(restored.Animations, static clip => Assert.Equal("same", clip.Name));
        Assert.NotEmpty(restored.Animations[1].MatrixTracks);
        Assert.Empty(restored.Animations[3].TransformTracks);
        Assert.Empty(restored.Animations[3].MorphTracks);
        var timeline = Assert.IsType<SceneAnimationTimeline>(imported.AnimationTimeline);
        Assert.Same(restored, timeline.Document);
        AssertPolicy(expected, timeline);
        AssertPolicy(expected, CaptureAnimationPolicy.CreateTimeline(restored, token));
        var layers = CaptureAnimationPolicy.CreateLayers(restored, 5.75, token);
        Assert.Equal(new SceneAnimationLayer[] { new(3, .75f, .75f), new(2, 5.75f, .25f), new(1, 0) }, layers);
        Assert.Same(bytes, imported.GetGlb(token).Glb);
        Assert.Same(bytes, imported.GetExportGlb(token).Glb);
        Assert.Equal(original, bytes);
    }

    /// <summary>An explicit empty selection remains rest-only rather than reactivating every retained source clip.</summary>
    [Fact]
    public void EmptyTimelineSurvivesReadbackWithoutDefaultSelection()
    {
        var token = TestContext.Current.CancellationToken;
        var prepared = ModelPreviewPreparation.FromTimeline(new(Scene(), [], token), 1, token);
        var imported = ModelPreviewPreparation.FromGlb(Assert.IsType<byte[]>(prepared.GetExportGlb(token).Glb),
            "empty selection", null, token);
        Assert.Null(imported.NativeUnsupportedReason);
        Assert.Empty(Assert.IsType<SceneAnimationTimeline>(imported.AnimationTimeline).Clips);
        Assert.Empty(CaptureAnimationPolicy.CreateLayers(Assert.IsType<ModelDocument>(imported.SharedScene), 3, token));
    }

    /// <summary>Only the named root field or exact Shared import envelope activates the policy.</summary>
    [Fact]
    public void UnknownMetadataRetainsExistingDefaultsAndDirectPolicyIsExplicit()
    {
        var token = TestContext.Current.CancellationToken;
        var absent = Scene("""{"unrelated":{"aweAnimationTimeline":{"version":99}}}""");
        Assert.Null(AweGlbTimelineReader.Read(absent, token));
        Assert.Equal(absent.Animations.Count, CaptureAnimationPolicy.CreateTimeline(absent, token).Clips.Count);
        var direct = Scene("{\"aweAnimationTimeline\":" + Policy + "}");
        var timeline = Assert.IsType<SceneAnimationTimeline>(AweGlbTimelineReader.Read(direct, token));
        Assert.Same(direct, timeline.Document);
        var clip = Assert.Single(timeline.Clips);
        Assert.Equal(0, clip.ClipIndex);
        Assert.Equal(2, clip.IntervalEndSeconds);
        Assert.Equal(.75f, clip.Weight);
        Assert.True(clip.Loop);
    }

    /// <summary>Known malformed declarations cannot silently select a default timeline.</summary>
    /// <param name="failure">The schema, identity or numeric condition that invalidates the policy.</param>
    [Theory]
    [InlineData("unknown field")]
    [InlineData("missing nullable field")]
    [InlineData("duplicate source index")]
    [InlineData("wrong mapping")]
    [InlineData("absent source index")]
    [InlineData("negative weight")]
    [InlineData("nonfinite interval")]
    [InlineData("loop without interval")]
    [InlineData("wrong Boolean")]
    [InlineData("duplicate field")]
    [InlineData("null policy")]
    public void MalformedPolicyRefusesWithoutChangingSource(string failure)
    {
        var policy = JsonNode.Parse(Policy)!.AsObject();
        var row = policy["clips"]![0]!.AsObject();
        switch (failure)
        {
            case "unknown field": row["future"] = true; break;
            case "missing nullable field": row.Remove("animationIndex"); break;
            case "duplicate source index": policy["clips"]!.AsArray().Add(row.DeepClone()); break;
            case "wrong mapping": row["animationIndex"] = 1; break;
            case "absent source index": row["sourceClipIndex"] = 99; break;
            case "negative weight": row["weight"] = -1; break;
            case "nonfinite interval": row["intervalEndSeconds"] = JsonNode.Parse("1e100"); break;
            case "loop without interval": row["intervalEndSeconds"] = null; break;
            case "wrong Boolean": row["loop"] = "true"; break;
        }
        var text = failure == "null policy" ? "null" : policy.ToJsonString();
        if (failure == "duplicate field") text = text.Replace("\"version\":1", "\"version\":1,\"version\":1", StringComparison.Ordinal);
        var scene = Scene("{\"aweAnimationTimeline\":" + text + "}");
        var original = scene.ExtrasJson;
        Assert.Throws<InvalidDataException>(() => AweGlbTimelineReader.Read(scene, TestContext.Current.CancellationToken));
        Assert.Throws<InvalidDataException>(() => CaptureAnimationPolicy.CreateTimeline(scene, TestContext.Current.CancellationToken));
        Assert.Equal(original, scene.ExtrasJson);
    }

    /// <summary>Ambiguous envelope declarations, legacy-only indices and synthesized native clips cannot be guessed.</summary>
    /// <param name="failure">The missing or contradictory source-index evidence.</param>
    [Theory]
    [InlineData("both envelopes")]
    [InlineData("legacy matrix")]
    [InlineData("unwitnessed native clip")]
    public void AmbiguousSourceMappingRefuses(string failure)
    {
        var policy = JsonNode.Parse(Policy)!;
        var extras = new JsonObject { ["aweAnimationTimeline"] = policy };
        var root = new JsonObject
        {
            ["glTF"] = new JsonObject
            { ["animations"] = new JsonArray(new JsonObject(), new JsonObject()), ["extras"] = extras }
        };
        if (failure == "both envelopes") root["aweAnimationTimeline"] = policy.DeepClone();
        if (failure == "legacy matrix") extras["aweMatrixAnimations"] = new JsonObject { ["version"] = 1, ["clips"] = new JsonArray() };
        if (failure == "unwitnessed native clip")
        {
            policy["clips"]![0]!["sourceClipIndex"] = 3;
            policy["clips"]![0]!["animationIndex"] = null;
        }
        Assert.Throws<InvalidDataException>(() => AweGlbTimelineReader.Read(Scene(root.ToJsonString()), TestContext.Current.CancellationToken));
    }

    /// <summary>Selection count admission occurs before allocating or accepting an oversized policy.</summary>
    [Fact]
    public void SelectedClipLimitIsEnforced()
    {
        var rows = string.Join(',', Enumerable.Repeat(Row, SceneAnimationTimeline.MaximumClips + 1));
        var scene = Scene("{\"aweAnimationTimeline\":{\"version\":1,\"clips\":[" + rows + "]}}");
        Assert.Throws<InvalidDataException>(() => AweGlbTimelineReader.Read(scene, TestContext.Current.CancellationToken));
    }

    /// <summary>An unsupported protocol remains an explicit native capability failure while exact original GLB bytes remain exportable.</summary>
    [Fact]
    public void UnsupportedRevisionRetainsOriginalBytesWithoutInventingPolicy()
    {
        var token = TestContext.Current.CancellationToken;
        var prepared = ModelPreviewPreparation.FromTimeline(new(Scene(), [new(0, 1, loop: true)], token), 1, token);
        var bytes = RewriteJson(Assert.IsType<byte[]>(prepared.GetExportGlb(token).Glb),
            json => json["extras"]!["aweAnimationTimeline"]!["version"] = 2);
        var original = (byte[])bytes.Clone();
        var imported = ModelPreviewPreparation.FromGlb(bytes, "future timeline", null, token);
        Assert.Null(imported.SharedScene);
        Assert.Null(imported.AnimationTimeline);
        Assert.Contains("aweAnimationTimeline version 1", imported.NativeUnsupportedReason);
        Assert.Same(bytes, imported.GetExportGlb(token).Glb);
        Assert.Equal(original, bytes);
        var direct = Scene("""{"aweAnimationTimeline":{"version":2,"clips":[]}}""");
        Assert.Throws<NotSupportedException>(() => AweGlbTimelineReader.Read(direct, token));
    }

    /// <summary>Cancellation keeps its original token and does not alter retained source metadata.</summary>
    [Fact]
    public void CancellationPrecedesMetadataParsing()
    {
        var scene = Scene("{\"aweAnimationTimeline\":" + Policy + "}");
        var before = scene.ExtrasJson;
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        var error = Assert.Throws<OperationCanceledException>(() => AweGlbTimelineReader.Read(scene, canceled.Token));
        Assert.Equal(canceled.Token, error.CancellationToken);
        Assert.Equal(before, scene.ExtrasJson);
    }

    /// <summary>Compares all selected descriptors in their original independent order.</summary>
    private static void AssertPolicy(SceneAnimationTimeline expected, SceneAnimationTimeline actual) =>
        Assert.Equal(expected.Clips.Select(static clip => (clip.ClipIndex, clip.IntervalEndSeconds, clip.Loop, clip.Weight)),
            actual.Clips.Select(static clip => (clip.ClipIndex, clip.IntervalEndSeconds, clip.Loop, clip.Weight)));

    /// <summary>Creates duplicate-named standard, matrix-only and presentation-only clips over independent exact targets.</summary>
    private static ModelDocument Scene(string? extras = null)
    {
        var primitive = new ScenePrimitive("triangle",
            [new SceneVertex(Vector3.Zero, Vector3.UnitZ, Vector4.One, Vector2.Zero),
             new SceneVertex(Vector3.UnitX, Vector3.UnitZ, Vector4.One, Vector2.Zero),
             new SceneVertex(Vector3.UnitY, Vector3.UnitZ, Vector4.One, Vector2.Zero)], [0, 1, 2],
            morphTargets: [new SceneMorphTarget("move", [Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ])]);
        return new ModelDocument("AWE-test", "timeline", [new SceneDefinition("scene", [0, 1, 2])],
            [new SceneNode("mesh", new SceneTrs(Vector3.Zero, Quaternion.Identity, Vector3.One), meshIndex: 0,
                presentation: new SceneNodePresentation(flipbook: new SceneFlipbookFrame("timeline-frames", 0, 2, 4))),
             new SceneNode("matrix", Matrix4x4.Identity),
             new SceneNode("next frame", Matrix4x4.CreateTranslation(0, 0, 1), meshIndex: 0,
                presentation: new SceneNodePresentation(flipbook: new SceneFlipbookFrame("timeline-frames", 1, 2, 4)))],
            [new SceneMesh("mesh", [primitive])],
            animations:
            [new("same", [], transformTracks: [new(0, SceneTransformProperty.Translation, [0, 1], [0, 0, 0, 1, 0, 0])], durationSeconds: 1),
             new("same", [], matrixTracks: [new(1, [0, 1], [Matrix4x4.Identity, Matrix4x4.CreateTranslation(0, 1, 0)], SceneMatrixInterpolation.NextKey)], durationSeconds: 1),
             new("same", [new SceneMorphTrack(0, 1, [0, 2], [0, 1])], durationSeconds: 2),
             new("same", [], durationSeconds: 4)], extrasJson: extras);
    }

    /// <summary>Changes only the small synthetic GLB JSON chunk while retaining exact binary payload and alignment.</summary>
    private static byte[] RewriteJson(byte[] bytes, Action<JsonObject> change)
    {
        var previousLength = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(12));
        var json = JsonNode.Parse(bytes.AsSpan(20, previousLength))!.AsObject();
        change(json);
        var encoded = Encoding.UTF8.GetBytes(json.ToJsonString());
        var alignedLength = (encoded.Length + 3) & ~3;
        var result = new byte[bytes.Length - previousLength + alignedLength];
        bytes.AsSpan(0, 20).CopyTo(result);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(8), result.Length);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(12), alignedLength);
        encoded.CopyTo(result.AsSpan(20));
        result.AsSpan(20 + encoded.Length, alignedLength - encoded.Length).Fill(0x20);
        bytes.AsSpan(20 + previousLength).CopyTo(result.AsSpan(20 + alignedLength));
        return result;
    }
}
