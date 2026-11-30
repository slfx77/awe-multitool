// SPDX-License-Identifier: 0BSD
using System.Diagnostics;
using System.Numerics;
using System.Text;
using System.Text.Json;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Formats.Granny;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;
using Slfx77.Multitool.Media.Processes;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Qualifies AWE's original Granny reader and registered Blender conversion through saved native skin deformation.</summary>
public sealed class GrannyBlenderAnimationIntegrationTests
{
    private static readonly float[] SampleTimes = [0, .25f, .75f, 1, 1.5f, 2, .5f];
    private static readonly float[] SourceKnots = [0, 2];
    private static readonly float[] SourcePositions = [0, 0, 0, 4, 0, 0];
    private static readonly float[] SourceRotations = [0, 0, 0, 1, 0, 0, .70710677f, .70710677f];

    /// <summary>Converts original GR2 model and external animation occurrences, reopens the blend and compares evaluated vertices to the prepared Core scene.</summary>
    /// <remarks>Requires explicit test selection and MULTITOOL_BLENDER_PATH. All subprocesses are hidden, owned, canceled on timeout and memory bounded.</remarks>
    [Fact(Explicit = true)]
    public async Task RegisteredGrannyAnimationPreservesSavedBlenderDeformation()
    {
        var executable = Environment.GetEnvironmentVariable("MULTITOOL_BLENDER_PATH");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(executable), "Set MULTITOOL_BLENDER_PATH to run actual headless Blender conversion.");
        Assert.NotNull(executable);
        Assert.True(Path.IsPathFullyQualified(executable) && File.Exists(executable));
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.CancelAfter(TimeSpan.FromMinutes(3));
        var token = cancellation.Token;
        var directory = Directory.CreateTempSubdirectory("awe-granny-blender-").FullName;
        try
        {
            await using var source = new GrannyModelSourceTestSource();
            var bytes = GrannyModelSourceFixture.Encode(Gr2BindShearFixture.Create(true, Matrix4x4.Identity));
            var model = source.Add("models/body.gr2", bytes, "model-occurrence");
            var animation = source.Add("clips/idle.gr2", Gr2RootPlacementFixture.Create(), "animation-occurrence");
            var readerOptions = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [GrannyModelSourceOptions.AnimationSourceOption] = "clips/idle.gr2",
                [GrannyModelSourceOptions.AnimationOccurrenceOption] = "animation-occurrence"
            };
            var appOptions = new Dictionary<string, string>(readerOptions, StringComparer.Ordinal)
            {
                [AseModelUnits.OptionName] = "1"
            };
            var readers = ModelWorkflow.CreateReaders();
            var writers = ModelWorkflow.CreateWriters();
            var item = new ModelSourceItem(source, model);
            ModelDocument prepared;
            using (var stream = new MemoryStream(bytes, writable: false))
            await using (var cache = new AseModelReadCache())
            {
                prepared = readers.GetReader("awt.gr2").Read(item,
                    new ModelReadContext(item, stream, cache, ModelNativeDetail.Full, appOptions), token).Document;
                Assert.True(stream.CanRead);
            }
            AssertPreparedFeatures(prepared);
            Assert.Contains(prepared.NativeStates, state => state.Kind == "awt.granny.source" &&
                state.SourceLocation?.AssetReference == animation.Reference);

            var output = Path.Combine(directory, "granny-animation.blend");
            var input = ModelInputItem.File(item, Path.Combine(directory, "body.gr2"));
            var writerOptions = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["blender"] = executable,
                ["blender-memory"] = "2",
                ["blender-timeout"] = "1"
            };
            var request = ModelWorkflow.CreateConversionRequest([input], output,
                new ModelConvertOptions("blend", 1, false, writerOptions: writerOptions), 1,
                null, readerOptions, token);
            var memory = new ModelMemoryGate(() => new ModelMemorySample(64L * 1024 * 1024 * 1024));
            var result = await new ModelConvertOperation(new ModelOutputPlanner(readers, writers), writers, memory)
                .ExecuteAsync(request, token);
            await ModelWorkflow.RetireReturnedResourcesAsync(result);
            var converted = Assert.Single(result.Items);
            Assert.True(converted.Outcome == ModelItemOutcome.Converted,
                $"Expected Converted, received {converted.Outcome}: {converted.Reason}");
            Assert.True(converted.BytesWritten > 0);
            Assert.NotNull(converted.Coverage);
            Assert.NotNull(converted.Fidelity);
            Assert.Equal(0, converted.Fidelity.Pending);
            Assert.NotNull(converted.Memory);
            Assert.False(source.Disposed);
            Assert.Contains(model.Reference, source.Opened);
            Assert.Contains(animation.Reference, source.Opened);
            Assert.All(source.Opened, reference => Assert.True(reference == model.Reference || reference == animation.Reference));

            var script = Path.Combine(directory, "readback.py");
            var receipt = Path.Combine(directory, "readback.json");
            await File.WriteAllTextAsync(script, ReadbackScript, token);
            var start = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (var argument in new[] { "--background", "--factory-startup", "--python-exit-code", "1", "--python", script, "--", output, receipt })
                start.ArgumentList.Add(argument);
            var limits = new MediaProcessOptions(maximumStandardOutputBytes: 64 * 1024, diagnosticName: "AWE Granny Blender readback")
            {
                ExecutionLimits = new MediaProcessExecutionLimits(TimeSpan.FromMinutes(1), 2L << 30)
            };
            var readback = await MediaProcessRunner.RunAsync(start, limits, token);
            Assert.True(readback.ExitCode == 0,
                $"Readback exited {readback.ExitCode}: {readback.StandardError}\n{Encoding.UTF8.GetString(readback.StandardOutput.Span)}");
            Assert.InRange(new FileInfo(receipt).Length, 1, 64 * 1024);
            using var payload = JsonDocument.Parse(await File.ReadAllBytesAsync(receipt, token));
            AssertReceipt(prepared, payload.RootElement, token);
        }
        finally
        {
            var owned = Path.GetFullPath(directory);
            Assert.StartsWith(Path.GetFullPath(Path.GetTempPath()), owned, StringComparison.OrdinalIgnoreCase);
            Assert.StartsWith("awe-granny-blender-", new DirectoryInfo(owned).Name, StringComparison.Ordinal);
            Directory.Delete(owned, recursive: true);
        }
    }

    /// <summary>Requires real geometry and skin plus the original typed SRT curve, without replacing it with sampled TRS keys.</summary>
    private static void AssertPreparedFeatures(ModelDocument document)
    {
        Assert.Equal("awt.gr2", document.SourceFormat);
        Assert.Single(document.Meshes);
        Assert.Single(document.Meshes[0].Primitives);
        Assert.Equal(3, document.Meshes[0].Primitives[0].Vertices.Count);
        Assert.Equal(2, Assert.Single(document.Skins).JointNodeIndices.Count);
        var clip = Assert.Single(document.Animations);
        Assert.Empty(clip.TransformTracks);
        var track = Assert.Single(clip.MatrixTracks);
        Assert.Equal(SceneMatrixInterpolation.Granny2Srt, track.Interpolation);
        Assert.Empty(track.Times);
        Assert.Empty(track.Matrices);
        Assert.Equal("Bone_00", document.Nodes[track.NodeIndex].Name);
        Assert.Contains(track.NodeIndex, document.Skins[0].JointNodeIndices);
        var curve = Assert.IsType<SceneGranny2SrtCurve>(track.Granny2Srt);
        var translation = Assert.IsType<SceneGrannyCurve>(curve.Translation);
        Assert.Equal(1, translation.Degree);
        Assert.Equal(3, translation.ComponentCount);
        Assert.Equal(SourceKnots, translation.Times);
        Assert.Equal(SourcePositions, translation.ControlPoints);
        var rotation = Assert.IsType<SceneGrannyCurve>(curve.Rotation);
        Assert.Equal(1, rotation.Degree);
        Assert.Equal(4, rotation.ComponentCount);
        Assert.Equal(SourceKnots, rotation.Times);
        Assert.Equal(SourceRotations, rotation.ControlPoints);
        Assert.Empty(curve.ScaleRows);
        Assert.Empty(clip.TransformBases);
        Assert.Empty(clip.MorphTracks);
        Assert.Equal(2, clip.DurationSeconds);
        var root = document.Nodes[track.NodeIndex];
        Assert.Null(root.LocalTrs);
        Assert.Null(root.LocalLinearTrs);
        var frame = Assert.IsType<SceneGranny2Frame>(root.Granny2Transform);
        Assert.Equal(SceneGranny2TransformComponents.Translation | SceneGranny2TransformComponents.Rotation |
            SceneGranny2TransformComponents.ScaleShear, frame.Components);
        Assert.Equal(SceneGranny2Precision.Pc24, frame.Precision);
        Assert.Equal(Vector3.Zero, frame.Transform.Translation);
        Assert.Equal(Quaternion.Identity, frame.Transform.Rotation);
        // The fixture's native scale block is transposed once into the scene's row-vector convention.
        var shear = new Matrix4x4(1, 0, 0, 0, 2, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);
        Assert.Equal(shear, frame.Transform.ScaleShear);
        Assert.Equal(shear, root.LocalTransform);
        Assert.Equal(frame.Transform, curve.BindFrame);
        Assert.Equal(SceneGranny2TransformComponents.Translation | SceneGranny2TransformComponents.Rotation,
            curve.Components);
        Assert.Equal(SceneGranny2Precision.Pc53, curve.BindingPrecision);
        Assert.Equal(SceneGranny2Precision.Pc24, curve.SamplingPrecision);
    }

    /// <summary>Checks actual action metadata and document-space evaluated skin vertices after reopening the converted file.</summary>
    private static void AssertReceipt(ModelDocument source, JsonElement receipt, CancellationToken token)
    {
        Assert.True(receipt.GetProperty("background").GetBoolean());
        Assert.Equal(32, receipt.GetProperty("fps").GetInt32());
        Assert.Equal(1, receipt.GetProperty("armatureModifiers").GetInt32());
        var action = Assert.Single(receipt.GetProperty("actions").EnumerateArray());
        Assert.Equal(0, action.GetProperty("sourceIndex").GetInt32());
        Assert.Equal(source.Animations[0].MatrixTracks[0].NodeIndex, action.GetProperty("node").GetInt32());
        Assert.Equal(["LocalMatrix"], action.GetProperty("properties").EnumerateArray().Select(value => value.GetString()));
        var evaluator = new ScenePoseEvaluator(source, token);
        var pose = evaluator.CreateWorkspace(0, token);
        Assert.Single(pose.Instances);
        var samples = receipt.GetProperty("samples").EnumerateArray().ToArray();
        Assert.Equal(SampleTimes.Length, samples.Length);
        for (var index = 0; index < SampleTimes.Length; index++)
        {
            var time = SampleTimes[index];
            evaluator.EvaluateClip(pose, 0, time, token);
            var sample = samples[index];
            Assert.Equal(time, sample.GetProperty("time").GetSingle());
            Assert.Equal(pose.Instances[0].NodeIndex, sample.GetProperty("node").GetInt32());
            Assert.Equal(pose.Instances[0].PrimitiveIndex, sample.GetProperty("primitive").GetInt32());
            var expected = pose.GetWorldPositions(0).Span;
            var vertices = sample.GetProperty("vertices");
            Assert.Equal(expected.Length, vertices.GetArrayLength());
            for (var vertex = 0; vertex < expected.Length; vertex++)
            {
                var actual = new Vector3(vertices[vertex][0].GetSingle(), vertices[vertex][1].GetSingle(), vertices[vertex][2].GetSingle());
                Assert.InRange(Vector3.Distance(expected[vertex], actual), 0, .008f);
            }
        }
    }

    private const string ReadbackScript = """
        import bpy
        import json
        import math
        import sys

        blend_path, receipt_path = sys.argv[sys.argv.index("--") + 1:]
        bpy.ops.wm.open_mainfile(filepath=blend_path)
        scene = bpy.context.scene
        root = next(obj for obj in scene.objects if "mt_root_matrix" in obj)
        meshes = sorted((obj for obj in scene.objects if obj.type == "MESH"
                         and "mt_skin_index" in obj and "mt_primitive_index" in obj),
                        key=lambda obj: (obj["mt_node_index"], obj["mt_primitive_index"]))
        actions = [action for action in bpy.data.actions if "mt_animation_index" in action]
        result = {
            "background": bpy.app.background, "fps": scene.render.fps,
            "armatureModifiers": sum(mod.type == "ARMATURE" for obj in meshes for mod in obj.modifiers),
            "actions": [{"sourceIndex": action["mt_animation_index"], "node": action["mt_node_index"],
                         "properties": [channel["property"] for channel in json.loads(action["mt_animation_channels"])]}
                        for action in actions], "samples": []
        }
        assert len(meshes) == 1, "Expected the prepared original Granny primitive"
        for seconds in (0.0, 0.25, 0.75, 1.0, 1.5, 2.0, 0.5):
            frame = seconds * 32
            scene.frame_set(math.floor(frame), subframe=frame - math.floor(frame))
            graph = bpy.context.evaluated_depsgraph_get()
            graph.update()
            undo_basis = root.evaluated_get(graph).matrix_world.inverted()
            for obj in meshes:
                evaluated = obj.evaluated_get(graph)
                mesh = evaluated.to_mesh()
                try:
                    source_world = undo_basis @ evaluated.matrix_world
                    result["samples"].append({"time": seconds, "node": obj["mt_node_index"],
                        "primitive": obj["mt_primitive_index"], "vertices": [list(source_world @ vertex.co) for vertex in mesh.vertices]})
                finally:
                    evaluated.to_mesh_clear()
        payload = json.dumps(result, separators=(",", ":"), allow_nan=False)
        assert len(payload.encode("utf-8")) <= 65536, "Readback exceeded its bounded receipt"
        with open(receipt_path, "w", encoding="utf-8") as stream:
            stream.write(payload)
        """;
}
