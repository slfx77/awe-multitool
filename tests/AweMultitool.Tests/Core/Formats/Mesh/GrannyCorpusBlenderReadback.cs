// SPDX-License-Identifier: 0BSD

using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Media.Processes;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Reopens a real registered-writer output and returns bounded source-space skin samples and exact retained metadata.</summary>
internal static class GrannyCorpusBlenderReadback
{
    /// <summary>Runs one hidden, bounded native readback and checks every saved vertex without importing a second source model.</summary>
    internal static async Task CheckAsync(ModelDocument source, string output, string executable,
        string directory, ModelFidelityReport fidelity, CancellationToken token)
    {
        var clip = Assert.Single(source.Animations);
        var duration = Assert.IsType<float>(clip.DurationSeconds);
        var script = Path.Combine(directory, "readback.py");
        var receipt = Path.Combine(directory, "readback.json");
        await File.WriteAllTextAsync(script, Script, token);
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var argument in new[] { "--background", "--factory-startup", "--python-exit-code", "1", "--python", script,
                     "--", output, receipt, duration.ToString("R", CultureInfo.InvariantCulture) })
            start.ArgumentList.Add(argument);
        var limits = new MediaProcessOptions(64 * 1024, diagnosticName: "AWE corpus Blender readback")
        {
            ExecutionLimits = new MediaProcessExecutionLimits(TimeSpan.FromMinutes(1), 2L << 30)
        };
        var process = await MediaProcessRunner.RunAsync(start, limits, token);
        Assert.True(process.ExitCode == 0,
            $"Native readback exited {process.ExitCode}: {process.StandardError}\n{Encoding.UTF8.GetString(process.StandardOutput.Span)}");
        Assert.InRange(new FileInfo(receipt).Length, 1, 16 * 1024 * 1024);
        using var payload = JsonDocument.Parse(await File.ReadAllBytesAsync(receipt, token));
        var root = payload.RootElement;
        Assert.True(root.GetProperty("background").GetBoolean());
        Assert.Equal(source.SourceIdentity, root.GetProperty("sourceIdentity").GetString());
        Assert.Equal(32, root.GetProperty("fps").GetInt32());
        var retainedClip = Assert.Single(root.GetProperty("sources").EnumerateArray());
        Assert.Equal(0, retainedClip.GetProperty("sourceIndex").GetInt32());
        Assert.Equal(clip.Name, retainedClip.GetProperty("name").GetString());
        Assert.Equal(duration, retainedClip.GetProperty("durationSeconds").GetSingle());
        CheckRawSources(clip, retainedClip.GetProperty("metadata"));
        var native = clip.MatrixTracks.Any(static track => track.Granny2Srt is not null);
        if (native)
        {
            var rest = root.GetProperty("rawRest");
            Assert.Equal(source.Nodes.Count(static node => node.Granny2Transform is not null), rest.GetArrayLength());
            foreach (var item in rest.EnumerateArray())
            {
                var frame = Assert.IsType<SceneGranny2Frame>(source.Nodes[item.GetProperty("node").GetInt32()].Granny2Transform);
                var encoded = item.GetProperty("frame");
                Assert.Equal("GRANNY2_2_4_0_10_NATIVE_FRAME", encoded.GetProperty("policy").GetString());
                Assert.Equal("sourceMetadataOnly", encoded.GetProperty("execution").GetString());
                Assert.Equal((int)frame.Components, encoded.GetProperty("components").GetInt32());
                Assert.Equal(frame.Precision.ToString(), encoded.GetProperty("precision").GetString());
                Assert.Equal(GrannyCorpusWriterAdoptionTests.FrameValues(frame.Transform).Select(BitConverter.SingleToInt32Bits),
                    encoded.GetProperty("frameBits").EnumerateArray().Select(static value => value.GetInt32()));
            }
        }
        var evaluator = GrannyCorpusWriterAdoptionTests.CreateEvaluator(source, token);
        var pose = evaluator.CreateWorkspace(source.DefaultSceneIndex, token);
        var samples = root.GetProperty("samples").EnumerateArray().ToArray();
        var times = GrannyCorpusWriterAdoptionTests.SampleTimes(clip);
        if (native)
        {
            evaluator.EvaluateRest(pose, token);
            CheckVertices(pose, root.GetProperty("rest"), 0, fidelity, true, false, token);
        }
        Assert.Equal(times.Length, samples.Length);
        for (var index = 0; index < times.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            evaluator.EvaluateClip(pose, 0, times[index], token);
            Assert.Equal(times[index], samples[index].GetProperty("seconds").GetSingle());
            CheckVertices(pose, samples[index].GetProperty("meshes"), times[index], fidelity, native, true, token);
        }
    }

    /// <summary>Checks actual evaluated meshes after undoing only Blender's declared output root, retaining AWE's Y-up hierarchy.</summary>
    private static void CheckVertices(ScenePoseWorkspace pose, JsonElement meshes, float seconds,
        ModelFidelityReport fidelity, bool native, bool animated, CancellationToken token)
    {
        var positionLimit = native ? GrannyCorpusWriterAdoptionTests.PhaseBound(fidelity, true, animated, false) : .0005;
        var normalLimit = native ? GrannyCorpusWriterAdoptionTests.PhaseBound(fidelity, true, animated, true) : 0;
        Assert.Equal(pose.Instances.Count, meshes.GetArrayLength());
        for (var instance = 0; instance < pose.Instances.Count; instance++)
        {
            var identity = pose.Instances[instance];
            var mesh = Assert.Single(meshes.EnumerateArray(), item => item.GetProperty("node").GetInt32() == identity.NodeIndex &&
                item.GetProperty("primitive").GetInt32() == identity.PrimitiveIndex);
            var vertices = mesh.GetProperty("vertices");
            var expected = pose.GetWorldPositions(instance).Span;
            Assert.Equal(expected.Length, vertices.GetArrayLength());
            for (var vertex = 0; vertex < expected.Length; vertex++)
            {
                var item = vertices[vertex];
                var actual = new Vector3(item[0].GetSingle(), item[1].GetSingle(), item[2].GetSingle());
                // This is a measured saved-consumer assertion under unit scale, not a claim of a new skin arithmetic certificate.
                Assert.True(Vector3.Distance(expected[vertex], actual) <= positionLimit,
                    string.Create(CultureInfo.InvariantCulture,
                        $"Blender node {identity.NodeIndex}, primitive {identity.PrimitiveIndex}, vertex {vertex}, t={seconds:R}: displacement {Vector3.Distance(expected[vertex], actual):R} exceeds {positionLimit:R}."));
            }
            if (!native) continue;
            var corners = mesh.GetProperty("corners");
            var normals = mesh.GetProperty("normals");
            Assert.Equal(pose.Document.Meshes[identity.MeshIndex].Primitives[identity.PrimitiveIndex].Indices.Count,
                corners.GetArrayLength());
            Assert.Equal(corners.GetArrayLength(), normals.GetArrayLength());
            for (var corner = 0; corner < corners.GetArrayLength(); corner++)
            {
                token.ThrowIfCancellationRequested();
                var item = normals[corner];
                var actual = new Vector3(item[0].GetSingle(), item[1].GetSingle(), item[2].GetSingle());
                GrannyCorpusWriterAdoptionTests.CheckNormal(
                    GrannyCorpusWriterAdoptionTests.SourceNormal(pose, identity, corners[corner].GetInt32(), token), actual, normalLimit);
            }
        }
    }

    /// <summary>Requires every original typed channel, raw signed bind and component domain in the saved native metadata.</summary>
    private static void CheckRawSources(SceneAnimation clip, JsonElement metadata)
    {
        Assert.Equal(clip.Name, metadata.GetProperty("sourceName").GetString());
        Assert.Equal(clip.DurationSeconds, metadata.GetProperty("authoredDurationSeconds").GetSingle());
        var channels = metadata.GetProperty("channels").EnumerateArray().ToArray();
        var typed = clip.MatrixTracks.Where(static track => track.GrannySrt is not null).ToArray();
        Assert.Equal(typed.Length, channels.Count(static channel => channel.TryGetProperty("grannySrt", out _)));
        foreach (var track in typed)
        {
            var retained = Assert.Single(channels, channel => channel.GetProperty("node").GetInt32() == track.NodeIndex &&
                channel.TryGetProperty("grannySrt", out _)).GetProperty("grannySrt");
            var source = track.GrannySrt!;
            Assert.Equal("GRANNY1_1_2B_PC53_DEFAULT", retained.GetProperty("policy").GetString());
            var bind = source.BindFrame;
            float[] original = [bind.Translation.X, bind.Translation.Y, bind.Translation.Z,
                bind.Rotation.X, bind.Rotation.Y, bind.Rotation.Z, bind.Rotation.W,
                bind.ScaleShear.M11, bind.ScaleShear.M12, bind.ScaleShear.M13,
                bind.ScaleShear.M21, bind.ScaleShear.M22, bind.ScaleShear.M23,
                bind.ScaleShear.M31, bind.ScaleShear.M32, bind.ScaleShear.M33];
            Assert.Equal(original.Select(BitConverter.SingleToInt32Bits),
                retained.GetProperty("bindFrameBits").EnumerateArray().Select(static value => value.GetInt32()));
            CheckCurve(source.Translation, retained.GetProperty("translation"));
            CheckCurve(source.Rotation, retained.GetProperty("rotation"));
            var rows = retained.GetProperty("scaleRows");
            Assert.Equal(source.ScaleRows.Count, rows.GetArrayLength());
            for (var row = 0; row < source.ScaleRows.Count; row++) CheckCurve(source.ScaleRows[row], rows[row]);
        }
        var native = clip.MatrixTracks.Where(static track => track.Granny2Srt is not null).ToArray();
        Assert.Equal(native.Length, channels.Count(static channel => channel.TryGetProperty("granny2Srt", out _)));
        foreach (var track in native)
        {
            var retained = Assert.Single(channels, channel => channel.GetProperty("node").GetInt32() == track.NodeIndex &&
                channel.TryGetProperty("granny2Srt", out _)).GetProperty("granny2Srt");
            var source = track.Granny2Srt!;
            Assert.Equal("GRANNY2_2_4_0_10_NONCYCLING_UNIT_WEIGHT", retained.GetProperty("policy").GetString());
            Assert.Equal("sourceMetadataOnly", retained.GetProperty("execution").GetString());
            Assert.Equal((int)source.Components, retained.GetProperty("components").GetInt32());
            Assert.Equal(source.BindingPrecision.ToString(), retained.GetProperty("bindingPrecision").GetString());
            Assert.Equal(source.SamplingPrecision.ToString(), retained.GetProperty("samplingPrecision").GetString());
            Assert.Equal(source.QuaternionMode.ToString(), retained.GetProperty("quaternionMode").GetString());
            Assert.Equal(GrannyCorpusWriterAdoptionTests.FrameValues(source.BindFrame).Select(BitConverter.SingleToInt32Bits),
                retained.GetProperty("bindFrameBits").EnumerateArray().Select(static value => value.GetInt32()));
            CheckCurve(source.Translation, retained.GetProperty("translation"));
            CheckCurve(source.Rotation, retained.GetProperty("rotation"));
            var rows = retained.GetProperty("scaleRows");
            Assert.Equal(source.ScaleRows.Count, rows.GetArrayLength());
            for (var row = 0; row < rows.GetArrayLength(); row++) CheckCurve(source.ScaleRows[row], rows[row]);
        }
    }

    /// <summary>Checks exact immutable source curve bits independently of Blender's generated numeric FCurves.</summary>
    private static void CheckCurve(SceneGrannyCurve? source, JsonElement retained)
    {
        if (source is null) { Assert.Equal(JsonValueKind.Null, retained.ValueKind); return; }
        Assert.Equal(source.Degree, retained.GetProperty("degree").GetInt32());
        Assert.Equal(source.ComponentCount, retained.GetProperty("componentCount").GetInt32());
        Assert.Equal(source.KnotSelection.ToString(), retained.GetProperty("knotSelection").GetString());
        Assert.Equal(BitConverter.SingleToInt32Bits(source.CurveDurationSeconds), retained.GetProperty("curveDurationBits").GetInt32());
        Assert.Equal(source.Times.Select(BitConverter.SingleToInt32Bits),
            retained.GetProperty("timeBits").EnumerateArray().Select(static value => value.GetInt32()));
        Assert.Equal(source.ControlPoints.Select(BitConverter.SingleToInt32Bits),
            retained.GetProperty("controlBits").EnumerateArray().Select(static value => value.GetInt32()));
    }

    private const string Script = """
        import bpy, json, math, struct, sys
        from mathutils import Matrix
        blend_path, receipt_path, duration = sys.argv[sys.argv.index("--") + 1:]
        def f32(value):
            return struct.unpack("<f", struct.pack("<f", value))[0]
        duration = f32(float(duration))
        bpy.ops.wm.open_mainfile(filepath=blend_path)
        scene = bpy.context.scene
        roots = [obj for obj in scene.objects if "mt_root_matrix" in obj]
        assert len(roots) == 1, "Expected one declared output coordinate root"
        root = roots[0]
        meshes = sorted((obj for obj in scene.objects if obj.type == "MESH" and "mt_node_index" in obj
                         and "mt_primitive_index" in obj), key=lambda obj: (obj["mt_node_index"], obj["mt_primitive_index"]))
        assert meshes, "No retained character geometry"
        result = {"background": bpy.app.background, "fps": scene.render.fps,
                  "sourceIdentity": scene["mt_source_identity"],
                  "rawRest": [{"node": obj["mt_node_index"], "frame": json.loads(obj["mt_granny2_transform"])}
                              for obj in scene.objects if "mt_granny2_transform" in obj],
                  "sources": json.loads(scene["mt_animation_sources"]), "samples": []}
        def sample(seconds):
            frame = seconds * 32
            scene.frame_set(math.floor(frame), subframe=frame-math.floor(frame))
            graph = bpy.context.evaluated_depsgraph_get()
            graph.update()
            undo_output = root.evaluated_get(graph).matrix_world.inverted()
            sample = {"seconds": seconds, "meshes": []}
            for obj in meshes:
                evaluated = obj.evaluated_get(graph)
                mesh = evaluated.to_mesh()
                try:
                    matrix = undo_output @ evaluated.matrix_world
                    normal_matrix = matrix.to_3x3().inverted().transposed() if result["rawRest"] else None
                    sample["meshes"].append({"node": obj["mt_node_index"], "primitive": obj["mt_primitive_index"],
                        "vertices": [list(matrix @ vertex.co) for vertex in mesh.vertices],
                        "corners": [loop.vertex_index for loop in mesh.loops],
                        "normals": [] if normal_matrix is None else
                            [list((normal_matrix @ normal.vector).normalized()) for normal in mesh.corner_normals]})
                finally:
                    evaluated.to_mesh_clear()
            return sample
        if result["rawRest"]:
            owners = [(obj, obj.animation_data.action, obj.animation_data.action_slot)
                      for obj in scene.objects if obj.animation_data is not None
                      and obj.animation_data.action is not None and "mt_local_matrix" in obj]
            assert owners, "No retained native animation owners"
            for obj, action, slot in owners:
                assert action["mt_animation_index"] == 0, "Wrong source action selected"
                obj.animation_data.action = None
                values = obj["mt_local_matrix"]
                obj.matrix_basis = Matrix.Identity(4)
                obj.matrix_parent_inverse = Matrix([values[index:index+4] for index in range(0, 16, 4)]).transposed()
            result["rest"] = sample(0)["meshes"]
            for obj, action, slot in owners:
                obj.animation_data.action = action
                obj.animation_data.action_slot = slot
        for seconds in (0.0, f32(duration * .25), f32(duration * .75), duration, f32(duration * .25)):
            result["samples"].append(sample(seconds))
        payload = json.dumps(result, separators=(",", ":"), allow_nan=False)
        assert len(payload.encode("utf-8")) <= 16 * 1024 * 1024, "Readback exceeds its bounded receipt"
        with open(receipt_path, "w", encoding="utf-8") as stream:
            stream.write(payload)
        """;
}
