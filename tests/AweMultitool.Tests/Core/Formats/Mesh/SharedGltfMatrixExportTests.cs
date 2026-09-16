using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks shared matrix preview export, retained disk output and unambiguous dual-protocol import.</summary>
public sealed class SharedGltfMatrixExportTests
{
    private static readonly float[] SampleTimes = [0, .25f, .75f, 1, 1.5f, 2, .25f];

    /// <summary>Both Granny producers preserve matrix-only clip ordering, shared accessors and exact posed skin geometry.</summary>
    /// <param name="kind">The explicit Granny producer admitted by the production preview exporter.</param>
    [Theory]
    [InlineData(ModelSourceKind.Granny1)]
    [InlineData(ModelSourceKind.Granny2)]
    public void ViewerUsesSharedMatrixKeysAndRetainsSourceClipOrder(ModelSourceKind kind)
    {
        var source = Fixture(kind);
        var bytes = Export(source);
        var graph = ModelRoot.ParseGLB(bytes);
        Assert.NotNull(graph.Extras?["multitoolSceneSource"]);
        Assert.Equal("combined", Assert.Single(graph.LogicalAnimations).Name);
        var canonical = Assert.IsType<JsonArray>(graph.Extras!["multitoolMatrixAnimations"]!["clips"]);
        var aliases = Assert.IsType<JsonArray>(graph.Extras["aweMatrixAnimations"]!["clips"]);
        Assert.Equal(2, canonical.Count);
        Assert.Equal(2, aliases.Count);
        Assert.Equal(0, canonical[0]!["clip"]!.GetValue<int>());
        Assert.Null(canonical[0]!["animation"]);
        Assert.Null(aliases[0]!["animation"]);
        Assert.Equal(1, canonical[1]!["clip"]!.GetValue<int>());
        Assert.Equal(0, canonical[1]!["animation"]!.GetValue<int>());
        Assert.Equal(0, aliases[1]!["animation"]!.GetValue<int>());
        for (var clip = 0; clip < canonical.Count; clip++)
        {
            Assert.Equal(source.SkeletalAnimations[clip].Name, canonical[clip]!["name"]!.GetValue<string>());
            Assert.True(JsonNode.DeepEquals(canonical[clip]!["name"], aliases[clip]!["name"]));
            Assert.True(JsonNode.DeepEquals(canonical[clip]!["duration"], aliases[clip]!["duration"]));
            var track = Assert.Single(canonical[clip]!["tracks"]!.AsArray())!;
            var alias = Assert.Single(aliases[clip]!["tracks"]!.AsArray())!;
            Assert.True(JsonNode.DeepEquals(track["node"], alias["node"]));
            Assert.True(JsonNode.DeepEquals(track["input"], alias["input"]));
            Assert.True(JsonNode.DeepEquals(track["output"], alias["output"]));
            Assert.Equal(clip == 0 ? "STEP_NEXT" : "LINEAR_EXTRAPOLATED_END", track["interpolation"]!.GetValue<string>());
            Assert.Equal(clip == 0 ? "STEP_NEXT" : "LINEAR", alias["interpolation"]!.GetValue<string>());
        }

        var prepared = ModelPreviewPreparation.FromGlb(bytes, source.Name, source.SourceIdentity,
            TestContext.Current.CancellationToken);
        Assert.Null(prepared.NativeUnsupportedReason);
        Assert.Same(bytes, prepared.GetGlb(TestContext.Current.CancellationToken).Glb);
        var actual = Assert.IsType<SceneDocument>(prepared.SharedScene);
        Assert.Equal(source.SkeletalAnimations.Select(static clip => clip.Name), actual.Animations.Select(static clip => clip.Name));
        Assert.All(actual.Animations, static clip => Assert.Single(clip.MatrixTracks));
        Assert.Empty(actual.Animations[0].TransformTracks);
        Assert.Single(actual.Animations[1].TransformTracks);
        AssertPoses(source, actual);
    }

    /// <summary>Disk interchange retains its established legacy matrix declaration and equivalent deformation.</summary>
    /// <param name="kind">The Granny producer whose disk-export contract must remain unchanged.</param>
    [Theory]
    [InlineData(ModelSourceKind.Granny1)]
    [InlineData(ModelSourceKind.Granny2)]
    public void DiskExportRetainsLegacyMatrixOutput(ModelSourceKind kind)
    {
        using var output = new ModelExportTestDirectory();
        var source = Fixture(kind);
        var saved = GltfModelExporter.Save(source, output.Root, "matrix", TestContext.Current.CancellationToken);
        Assert.Equal(1, saved.Triangles);
        var bytes = File.ReadAllBytes(Assert.IsType<string>(saved.OutputPath));
        var graph = ModelRoot.ParseGLB(bytes);
        Assert.Null(graph.Extras?["multitoolSceneSource"]);
        Assert.Null(graph.Extras?["multitoolMatrixAnimations"]);
        Assert.Equal(2, Assert.IsType<JsonArray>(graph.Extras?["aweMatrixAnimations"]?["clips"]).Count);
        var prepared = ModelPreviewPreparation.FromGlb(bytes, source.Name, source.SourceIdentity,
            TestContext.Current.CancellationToken);
        Assert.Null(prepared.NativeUnsupportedReason);
        AssertPoses(source, Assert.IsType<SceneDocument>(prepared.SharedScene));
    }

    /// <summary>Equal knots and keys outside the authored interval survive the shared path without sorting or clamping.</summary>
    /// <param name="kind">The explicit Granny producer with native next-knot semantics.</param>
    [Theory]
    [InlineData(ModelSourceKind.Granny1)]
    [InlineData(ModelSourceKind.Granny2)]
    public void NativeKnotsRemainExactAcrossSharedExport(ModelSourceKind kind)
    {
        var source = Fixture(kind);
        foreach (var clip in source.SkeletalAnimations)
        {
            var track = Assert.Single(clip.MatrixTracks);
            clip.MatrixTracks[0] = track with
            {
                Times = [-.5f, 0, 0, 3],
                Matrices = [track.Matrices[0], track.Matrices[1], track.Matrices[0], track.Matrices[^1]]
            };
        }
        var bytes = Export(source);
        Assert.NotNull(ModelRoot.ParseGLB(bytes).Extras?["multitoolSceneSource"]);
        var prepared = ModelPreviewPreparation.FromGlb(bytes, source.Name, source.SourceIdentity,
            TestContext.Current.CancellationToken);
        Assert.Null(prepared.NativeUnsupportedReason);
        AssertPoses(source, Assert.IsType<SceneDocument>(prepared.SharedScene));
    }

    /// <summary>A canonical matrix-only clip cannot also claim a standard clip's name in its legacy alias.</summary>
    [Fact]
    public void MatrixOnlyAliasCannotCollideWithAStandardClipName()
    {
        var source = Fixture(ModelSourceKind.Granny2);
        source.SkeletalAnimations[1].MatrixTracks.Clear();
        var bytes = Rewrite(Export(source), static root =>
        {
            root["extras"]!["multitoolMatrixAnimations"]!["clips"]![0]!["name"] = "combined";
            root["extras"]!["aweMatrixAnimations"]!["clips"]![0]!["name"] = "combined";
        });
        var failure = Assert.Throws<InvalidDataException>(() => ModelPreviewPreparation.FromGlb(bytes,
            source.Name, source.SourceIdentity, TestContext.Current.CancellationToken));
        Assert.Contains("collides with a standard animation", failure.Message, StringComparison.Ordinal);
    }

    /// <summary>Redundant legacy declarations must agree exactly rather than replacing, duplicating or silently simplifying canonical tracks.</summary>
    /// <param name="conflict">The independent identity, accessor or collection violation introduced into valid exporter output.</param>
    [Theory]
    [InlineData("name")]
    [InlineData("duration")]
    [InlineData("precise duration")]
    [InlineData("animation index")]
    [InlineData("missing animation")]
    [InlineData("extra animation")]
    [InlineData("input accessor")]
    [InlineData("output accessor")]
    [InlineData("node")]
    [InlineData("interpolation")]
    [InlineData("missing clip")]
    [InlineData("extra clip")]
    [InlineData("duplicate clip")]
    [InlineData("missing track")]
    [InlineData("extra track")]
    [InlineData("duplicate track")]
    [InlineData("missing field")]
    public void ConflictingAliasesFailPreparation(string conflict)
    {
        var bytes = Rewrite(Export(Fixture(ModelSourceKind.Granny2)), root => Mutate(root, conflict));
        Assert.Throws<InvalidDataException>(() => ModelPreviewPreparation.FromGlb(bytes, "conflicting aliases", null,
            TestContext.Current.CancellationToken));
    }

    /// <summary>A repeated scalar field cannot hide a contradictory earlier value through last-value JSON lookup.</summary>
    [Fact]
    public void DuplicateAliasFieldFailsPreparation()
    {
        var source = Export(Fixture(ModelSourceKind.Granny1));
        var root = Parse(source);
        var declaration = root["extras"]!["aweMatrixAnimations"]!.ToJsonString();
        const string marker = "\"duration\":2";
        Assert.Contains(marker, declaration, StringComparison.Ordinal);
        var repeated = declaration.Replace(marker, "\"duration\":1,\"duration\":2", StringComparison.Ordinal);
        var json = root.ToJsonString().Replace(declaration, repeated, StringComparison.Ordinal);
        var bytes = ReplaceJson(source, json);
        Assert.Throws<InvalidDataException>(() => ModelPreviewPreparation.FromGlb(bytes, "repeated field", null,
            TestContext.Current.CancellationToken));
    }

    /// <summary>Alias publication observes cancellation and reserved ownership before changing an already exported graph.</summary>
    [Fact]
    public void AliasPublicationDoesNotOverwriteReservedMetadataOrIgnoreCancellation()
    {
        var graph = ModelRoot.ParseGLB(Export(Fixture(ModelSourceKind.Granny1)));
        var before = graph.Extras!.ToJsonString();
        var canceled = new CancellationToken(canceled: true);
        var failure = Assert.Throws<OperationCanceledException>(() => AweGltfMatrixMetadata.Apply(graph, canceled));
        Assert.Equal(canceled, failure.CancellationToken);
        Assert.Equal(before, graph.Extras.ToJsonString());
        Assert.Throws<InvalidDataException>(() => AweGltfMatrixMetadata.Apply(graph, TestContext.Current.CancellationToken));
        Assert.Equal(before, graph.Extras.ToJsonString());
    }

    /// <summary>Shared admission must preserve AWE's rejection of unnamed clips and matrix targets that already own TRS channels.</summary>
    /// <param name="blankName">Whether the invalid source is an unnamed clip rather than a TRS matrix target.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InvalidSourceMatrixContractsRetainRejection(bool blankName)
    {
        var source = Fixture(ModelSourceKind.Granny1);
        if (blankName)
        {
            var original = source.SkeletalAnimations[0];
            var invalid = new ModelSkeletalAnimation { Name = " ", Duration = original.Duration };
            invalid.MatrixTracks.AddRange(original.MatrixTracks);
            source.SkeletalAnimations[0] = invalid;
        }
        else source.Nodes[1] = new ModelNode { Name = "scale-shear",
            LocalTrs = new ModelTrs(Vector3.Zero, Quaternion.Identity, Vector3.One) };
        Assert.Throws<InvalidDataException>(() => GltfModelExporter.BuildGlbBytes(source));
    }

    /// <summary>The implicit morph clip reserves idle even without an explicit document animation object.</summary>
    [Fact]
    public void ImplicitMorphNameCollisionRetainsLegacyRejection()
    {
        var source = Fixture(ModelSourceKind.Granny2);
        var original = source.SkeletalAnimations[0];
        var collision = new ModelSkeletalAnimation { Name = "idle", Duration = original.Duration };
        collision.MatrixTracks.AddRange(original.MatrixTracks);
        source.SkeletalAnimations[0] = collision;
        var mesh = source.Meshes[0];
        mesh.FrameTimes = [0, 1];
        var primitive = mesh.Primitives[0];
        mesh.Primitives[0] = new ModelPrimitive
        {
            Name = primitive.Name, MaterialIndex = primitive.MaterialIndex,
            Vertices = primitive.Vertices, Indices = primitive.Indices, VertexSkin = primitive.VertexSkin,
            MorphTargets = [Enumerable.Repeat(Vector3.UnitY, primitive.Vertices.Length).ToArray()]
        };
        Assert.Null(source.Animation);
        Assert.Throws<InvalidDataException>(() => GltfModelExporter.BuildGlbBytes(source));
    }

    /// <summary>Reuses real legacy-export geometry, placing the matrix-only clip before its mixed-channel counterpart.</summary>
    /// <param name="kind">The explicit application source family, independent of fixture filenames.</param>
    /// <returns>A one-skin source with next-key and extrapolating shear animation.</returns>
    private static ModelDocument Fixture(ModelSourceKind kind)
    {
        var original = NativeLegacyGlbFixture.MatrixAnimation();
        var source = new ModelDocument { Name = original.Name, SourceKind = kind, SourceIdentity = original.SourceIdentity };
        source.Materials.AddRange(original.Materials);
        source.Meshes.AddRange(original.Meshes);
        source.Nodes.AddRange(original.Nodes);
        source.Skins.AddRange(original.Skins);
        source.Scenes.AddRange(original.Scenes);
        source.SkeletalAnimations.Add(original.SkeletalAnimations[1]);
        source.SkeletalAnimations.Add(original.SkeletalAnimations[0]);
        source.RecomputeTriangleCount();
        return source;
    }

    /// <summary>Exercises the production viewer writer and requires actual geometry before inspecting metadata.</summary>
    /// <param name="source">The owned source fixture.</param>
    /// <returns>The original exported GLB payload.</returns>
    private static byte[] Export(ModelDocument source)
    {
        var result = GltfModelExporter.BuildGlbBytes(source);
        Assert.Equal(1, result.Triangles);
        return Assert.IsType<byte[]>(result.GlbBytes);
    }

    /// <summary>Compares skinned world positions and joint transforms against direct source adaptation while seeking both ways.</summary>
    /// <param name="source">The original unsimplified game model.</param>
    /// <param name="actual">The scene reopened from the exact exported bytes.</param>
    private static void AssertPoses(ModelDocument source, SceneDocument actual)
    {
        var token = TestContext.Current.CancellationToken;
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForNative(source, out var adapted, out var reason, token), reason);
        var expected = Assert.IsType<SceneDocument>(adapted);
        Assert.Single(actual.Skins);
        Assert.Equal(expected.Animations.Count, actual.Animations.Count);
        var expectedEvaluator = new ScenePoseEvaluator(expected, token);
        var actualEvaluator = new ScenePoseEvaluator(actual, token);
        var expectedPose = expectedEvaluator.CreateWorkspace(expected.DefaultSceneIndex, token);
        var actualPose = actualEvaluator.CreateWorkspace(actual.DefaultSceneIndex, token);
        Assert.Single(expectedPose.Instances);
        Assert.Single(actualPose.Instances);
        for (var clip = 0; clip < expected.Animations.Count; clip++)
        {
            var reference = expected.Animations[clip];
            var actualIndex = Enumerable.Range(0, actual.Animations.Count).Single(index => actual.Animations[index].Name == reference.Name);
            var restored = actual.Animations[actualIndex];
            Assert.Equal(reference.DurationSeconds, restored.DurationSeconds);
            var track = Assert.Single(reference.MatrixTracks);
            var restoredTrack = Assert.Single(restored.MatrixTracks);
            Assert.Equal(track.Interpolation, restoredTrack.Interpolation);
            Assert.Equal(track.Times, restoredTrack.Times);
            Assert.Equal(track.Matrices, restoredTrack.Matrices);
            Vector3[]? firstQuarter = null;
            for (var sample = 0; sample < SampleTimes.Length; sample++)
            {
                var time = SampleTimes[sample];
                expectedEvaluator.EvaluateClip(expectedPose, clip, time, token);
                actualEvaluator.EvaluateClip(actualPose, actualIndex, time, token);
                var positions = actualPose.GetWorldPositions(0).ToArray();
                AssertPositions(expectedPose.GetWorldPositions(0).ToArray(), positions);
                Assert.Equal(expectedPose.WorldMatrices.Span[track.NodeIndex], actualPose.WorldMatrices.Span[restoredTrack.NodeIndex]);
                if (sample == 1) firstQuarter = positions;
                else if (sample == SampleTimes.Length - 1) Assert.Equal(firstQuarter, positions);
            }
        }
    }

    /// <summary>Matches complete triangle positions independently of an exporter's valid vertex reordering.</summary>
    /// <param name="expected">The source-evaluated skin positions.</param>
    /// <param name="actual">The reopened output positions.</param>
    private static void AssertPositions(Vector3[] expected, Vector3[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        var remaining = actual.ToList();
        foreach (var point in expected)
        {
            var match = remaining.FindIndex(candidate => Vector3.Distance(point, candidate) < .0002f);
            Assert.True(match >= 0, $"Export lost posed vertex {point}.");
            remaining.RemoveAt(match);
        }
    }

    /// <summary>Changes one semantic declaration while leaving all canonical metadata and binary keys intact.</summary>
    /// <param name="root">The parsed valid viewer-export JSON.</param>
    /// <param name="conflict">The focused alias inconsistency to introduce.</param>
    private static void Mutate(JsonObject root, string conflict)
    {
        var clips = root["extras"]!["aweMatrixAnimations"]!["clips"]!.AsArray();
        var first = clips[0]!.AsObject();
        var second = clips[1]!.AsObject();
        var tracks = first["tracks"]!.AsArray();
        var track = tracks[0]!.AsObject();
        switch (conflict)
        {
            case "name": first["name"] = "unregistered clip"; break;
            case "duration": first["duration"] = 3; break;
            case "precise duration": first["duration"] = 2.0000000001d; break;
            case "animation index": second["animation"] = 1; break;
            case "missing animation": second.Remove("animation"); break;
            case "extra animation": first["animation"] = 0; break;
            case "input accessor": track["input"] = second["tracks"]![0]!["input"]!.DeepClone(); break;
            case "output accessor": track["output"] = second["tracks"]![0]!["output"]!.DeepClone(); break;
            case "node": track["node"] = 0; break;
            case "interpolation": track["interpolation"] = "LINEAR"; break;
            case "missing clip": clips.RemoveAt(0); break;
            case "extra clip": clips.Add(first.DeepClone()); clips[^1]!["name"] = "extra"; break;
            case "duplicate clip": second["name"] = first["name"]!.DeepClone(); break;
            case "missing track": tracks.Clear(); break;
            case "extra track": tracks.Add(track.DeepClone()); tracks[^1]!["node"] = 0; break;
            case "duplicate track": tracks.Add(track.DeepClone()); break;
            case "missing field": track.Remove("input"); break;
            default: throw new ArgumentOutOfRangeException(nameof(conflict));
        }
    }

    /// <summary>Reads only the JSON chunk of a real GLB without re-encoding its binary buffers.</summary>
    /// <param name="source">The valid production GLB.</param>
    /// <returns>An independent mutable JSON root.</returns>
    private static JsonObject Parse(byte[] source) => JsonNode.Parse(source.AsSpan(20,
        checked((int)BinaryPrimitives.ReadUInt32LittleEndian(source.AsSpan(12)))))!.AsObject();

    /// <summary>Applies one metadata mutation while preserving the original binary chunk byte for byte.</summary>
    /// <param name="source">The production-exported GLB.</param>
    /// <param name="mutate">The isolated protocol mutation.</param>
    /// <returns>A GLB differing only in JSON and the corresponding length headers.</returns>
    private static byte[] Rewrite(byte[] source, Action<JsonObject> mutate)
    {
        var root = Parse(source);
        mutate(root);
        return ReplaceJson(source, root.ToJsonString());
    }

    /// <summary>Replaces the JSON chunk, including deliberately repeated fields, without normalizing binary accessors.</summary>
    /// <param name="source">The valid original GLB owning the binary chunk.</param>
    /// <param name="jsonText">The replacement JSON text.</param>
    /// <returns>A correctly padded GLB retaining all binary bytes and offsets.</returns>
    private static byte[] ReplaceJson(byte[] source, string jsonText)
    {
        var originalLength = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(source.AsSpan(12)));
        var json = Encoding.UTF8.GetBytes(jsonText);
        var paddedLength = checked((json.Length + 3) & ~3);
        var result = new byte[checked(source.Length - originalLength + paddedLength)];
        source.AsSpan(0, 20).CopyTo(result);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(8), (uint)result.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(12), (uint)paddedLength);
        result.AsSpan(20, paddedLength).Fill(32);
        json.CopyTo(result, 20);
        source.AsSpan(20 + originalLength).CopyTo(result.AsSpan(20 + paddedLength));
        return result;
    }
}
