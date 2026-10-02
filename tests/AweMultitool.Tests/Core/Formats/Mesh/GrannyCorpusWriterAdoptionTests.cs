// SPDX-License-Identifier: 0BSD

using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Exercises independent registered writers against real production-prepared character and idle sources.</summary>
/// <remarks>These explicit corpus cases require the named installed builds. Blender additionally requires
/// MULTITOOL_BLENDER_PATH. A present but unsupported source fails with its actual writer reason; it is not skipped.
/// Pose comparisons qualify these retained samples against Shared's prepared source evaluator, not a new game-runtime oracle.</remarks>
public sealed class GrannyCorpusWriterAdoptionTests(TestPaths paths)
{
    /// <summary>Reads actual source pairs, retires their readers, writes the selected format and checks saved deformation and source metadata.</summary>
    /// <param name="game">The specific staged game edition.</param><param name="modelPath">The original model path in that installation.</param>
    /// <param name="animationPath">The independently selected idle path.</param><param name="format">The independently exercised registered writer.</param>
    [Theory(Explicit = true)]
    [InlineData(AweGame.JimmyVsNegatron, "grn/jimmybase.grn", "grn/jimmyidle.grn", "glb")]
    [InlineData(AweGame.JimmyVsNegatron, "grn/cindybase.grn", "grn/cindyidle.grn", "glb")]
    [InlineData(AweGame.JimmyVsNegatron, "grn/jimmybase.grn", "grn/jimmyidle.grn", "blend")]
    [InlineData(AweGame.JimmyVsNegatron, "grn/cindybase.grn", "grn/cindyidle.grn", "blend")]
    public async Task RegisteredWriterPreservesMeasuredCharacterPair(AweGame game, string modelPath,
        string animationPath, string format)
        => await CheckPairAsync(game, modelPath, animationPath, format);

    /// <summary>Independently selects the two raw Granny 2 corpus writers without rerunning the Granny 1 cases.</summary>
    /// <param name="format">The registered writer whose actual saved output is reopened.</param>
    [Theory(Explicit = true)]
    [InlineData("glb")]
    [InlineData("blend")]
    public async Task RegisteredGranny2WriterPreservesMeasuredReporterPair(string format)
        => await CheckPairAsync(AweGame.LightsCameraPants, "Models/NewsReporter/reporter_model.GR2",
            "Models/NewsReporter/reporter_idle1.GR2", format);

    /// <summary>Shares the unchanged corpus acquisition and public writer path across the two source generations.</summary>
    private async Task CheckPairAsync(AweGame game, string modelPath, string animationPath, string format)
    {
        var token = TestContext.Current.CancellationToken;
        var build = paths.Build(game);
        Assert.SkipUnless(build is not null, $"The {game} corpus build is not staged.");
        var model = build.File(modelPath);
        var animation = build.File(animationPath);
        Assert.SkipUnless(model is not null && animation is not null, $"The {modelPath} / {animationPath} pair is not staged.");
        var blender = Environment.GetEnvironmentVariable("MULTITOOL_BLENDER_PATH");
        if (format == "blend")
        {
            Assert.SkipWhen(string.IsNullOrWhiteSpace(blender), "Set MULTITOOL_BLENDER_PATH for saved Blender readback.");
            Assert.True(Path.IsPathFullyQualified(blender!) && File.Exists(blender));
        }
        using var temporary = new ModelExportTestDirectory();
        Directory.CreateDirectory(temporary.Root);
        var output = Path.Combine(temporary.Root, "character." + format);
        var options = new ModelConvertOptions(format, 1, false, writerOptions: format == "blend"
            ? new Dictionary<string, string> { ["blender"] = blender!, ["blender-memory"] = "2", ["blender-timeout"] = "2" }
            : null);
        // ReadAsync returns only the completed owned document: its stream, cache and folder source have all retired.
        var document = await ReadAsync(build, model, animation, output, options, token);
        var granny1 = game == AweGame.JimmyVsNegatron;
        AssertPrepared(document, granny1);
        var originalNodes = document.Nodes.ToArray();
        var originalClip = Assert.Single(document.Animations);
        var writers = ModelWorkflow.CreateWriters();
        var environment = await writers.PreflightAsync(options, token);
        var plan = writers.Plan(document, environment, options, token);
        Assert.Same(document, plan.Document);
        var result = await writers.WriteAsync(new ModelWriteRequest(plan, output), token);
        Assert.True(result.Outcome == ModelItemOutcome.Converted,
            $"{modelPath} -> {format}: {result.Outcome}: {result.Reason}\n" +
            string.Join("\n", result.Fidelity.Rows.Where(static row => row.Outcome is ModelFidelityOutcome.Degraded or ModelFidelityOutcome.Dropped)
                .Select(static row => row.ReasonCode + ": " + row.Description)));
        Assert.True(result.BytesWritten > 0);
        Assert.Equal(0, result.Fidelity.PendingCount);
        if (format == "glb") CheckGlb(document, ModelRoot.Load(output), result.Fidelity, granny1, token);
        else await GrannyCorpusBlenderReadback.CheckAsync(document, output, blender!, temporary.Root, result.Fidelity, token);
        Assert.Same(originalClip, Assert.Single(document.Animations));
        for (var index = 0; index < originalNodes.Length; index++) Assert.Same(originalNodes[index], document.Nodes[index]);
    }

    /// <summary>Uses the same source root, explicit animation option and units as the executable workflow, without retaining open inputs.</summary>
    private static async Task<ModelDocument> ReadAsync(CorpusBuild build, string model, string animation,
        string output, ModelConvertOptions options, CancellationToken token)
    {
        await using var source = new FolderAssetSource(build.InstalledDir);
        var input = ModelWorkflow.CreateFileInput(source, build.InstalledDir, model);
        var clip = ModelWorkflow.CreateFileInput(source, build.InstalledDir, animation);
        var readerOptions = new Dictionary<string, string>
        {
            [GrannyModelSourceOptions.AnimationSourceOption] = "./" + clip.Source.Reference.Path
        };
        var request = ModelWorkflow.CreateConversionRequest([input], output, options, 1, null, readerOptions, token);
        await using var stream = await input.Source.OpenReadAsync(token);
        await using var cache = new AseModelReadCache();
        var reader = ModelWorkflow.CreateReaders().GetReader(Path.GetExtension(model).Equals(".grn", StringComparison.OrdinalIgnoreCase)
            ? "awt.grn" : "awt.gr2");
        var read = reader.Read(input.Source, new ModelReadContext(input.Source, stream, cache,
            ModelNativeDetail.Full, request.AppOptions), token);
        Assert.True(stream.CanRead);
        Assert.Equal(input.Source.Reference.ToString(), read.Document.SourceIdentity);
        Assert.Equal(input.Source.Reference, read.Coverage.Source);
        Assert.Contains(read.Document.NativeStates, state => state.Kind == "awt.granny.source" &&
            state.SourceLocation?.AssetReference == clip.Source.Reference);
        return read.Document;
    }

    /// <summary>Requires real skinning, source-normalized Y-up and the intended generation's actual animation path.</summary>
    private static void AssertPrepared(ModelDocument document, bool granny1)
    {
        Assert.NotEmpty(document.Meshes);
        Assert.NotEmpty(document.Skins);
        Assert.Equal(1, document.Units!.MetersPerUnit);
        Assert.Equal(Vector3.UnitY, document.SourceBasis!.Up);
        Assert.Equal(SceneHandedness.RightHanded, document.SourceBasis.Handedness);
        Assert.True(document.SourceBasis.NormalizedByReader);
        var clip = Assert.Single(document.Animations);
        Assert.True(clip.DurationSeconds is > 0);
        if (granny1)
        {
            Assert.NotEmpty(clip.MatrixTracks);
            Assert.All(clip.MatrixTracks, static track => Assert.NotNull(track.GrannySrt));
            Assert.Contains(document.Nodes, static node => node.Name == "yup" && node.LocalTrs is not null);
            Assert.Contains(document.Nodes, static node => node.WorldComposition == SceneWorldComposition.Granny1Pc53);
        }
        else
        {
            Assert.Empty(clip.TransformTracks);
            Assert.NotEmpty(clip.MatrixTracks);
            Assert.All(clip.MatrixTracks, static track => Assert.NotNull(track.Granny2Srt));
            Assert.Contains(document.Nodes, static node => node.Granny2Transform is not null);
            var skins = document.Meshes.SelectMany(static mesh => mesh.Primitives)
                .Where(static primitive => primitive.SkinInfluences is not null).ToArray();
            Assert.NotEmpty(skins);
            Assert.All(skins, static primitive =>
            {
                Assert.Equal(4, primitive.SkinInfluences!.InfluencesPerVertex);
                Assert.Equal(primitive.Vertices.Count * 4, primitive.SkinInfluences.Granny2FourWeightBytes!.Count);
            });
        }
    }

    /// <summary>Retains actual node/palette identities and checks every output vertex at rest and repeated out-of-order clip samples.</summary>
    private static void CheckGlb(ModelDocument source, ModelRoot graph, ModelFidelityReport fidelity, bool granny1,
        CancellationToken token)
    {
        var originalClip = Assert.Single(source.Animations);
        var clip = Assert.Single(graph.LogicalAnimations);
        Assert.Equal(originalClip.Name, clip.Name);
        var native = granny1 ? null : CheckRawGranny2Glb(source, graph);
        Assert.Equal(source.Skins.Count, graph.LogicalSkins.Count);
        for (var skin = 0; skin < source.Skins.Count; skin++)
        {
            var original = source.Skins[skin];
            var outputSkin = native is null ? skin : Assert.Single(native["skinBindings"]!.AsArray()
                .Where(item => item!["sourceSkin"]!.GetValue<int>() == skin)
                .Select(item => item!["outputSkin"]!.GetValue<int>()).Distinct());
            var encoded = graph.LogicalSkins[outputSkin];
            Assert.Equal(original.JointNodeIndices.Count, encoded.JointsCount);
            for (var joint = 0; joint < encoded.JointsCount; joint++)
            {
                var pair = encoded.GetJoint(joint);
                Assert.Equal(OutputNode(native, original.JointNodeIndices[joint]), pair.Joint.LogicalIndex);
                Assert.Equal(original.InverseBindMatrices[joint], pair.InverseBindMatrix);
            }
        }
        if (granny1) CheckRawGlb(source, graph);
        var evaluator = CreateEvaluator(source, token);
        var pose = evaluator.CreateWorkspace(source.DefaultSceneIndex, token);
        evaluator.EvaluateRest(pose, token);
        CheckGlbPositions(pose, graph, null, 0, fidelity, native, token);
        foreach (var seconds in SampleTimes(originalClip))
        {
            token.ThrowIfCancellationRequested();
            evaluator.EvaluateClip(pose, 0, seconds, token);
            CheckGlbPositions(pose, graph, clip, seconds, fidelity, native, token);
        }
    }

    /// <summary>Requires completed phase evidence under the writer's unchanged position or angular allowance.</summary>
    internal static double PhaseBound(ModelFidelityReport report, bool blender, bool animated, bool normal)
    {
        var component = normal ? "normal" : "position";
        var phase = animated ? "animated-" : "static-";
        var feature = blender ? "geometry/native-" + component : "transform/granny2-" + phase + component;
        var kind = animated ? SceneElementKind.Animation : SceneElementKind.Document;
        var row = Assert.Single(report.Rows, row => row.FeatureId == feature && row.Target.Kind == kind &&
            (!animated || row.Target.Index == 0));
        Assert.False(row.IsPending);
        Assert.NotNull(row.Bounds);
        Assert.True(row.Bounds.IsWithinLimit);
        Assert.Equal(normal ? .1 : .0005, row.Bounds.MaximumError);
        return Assert.IsType<double>(row.Bounds.ObservedError);
    }

    /// <summary>Uses all original raw byte lanes and the exact source palette without normalizing source amplitude.</summary>
    internal static Vector3 SourceNormal(ScenePoseWorkspace pose, ScenePoseInstance instance, int vertex,
        CancellationToken token)
    {
        var primitive = pose.Document.Meshes[instance.MeshIndex].Primitives[instance.PrimitiveIndex];
        var normal = primitive.Vertices[vertex].Normal;
        if (instance.SkinIndex is { } skin)
        {
            var influences = Assert.IsType<SceneSkinInfluences>(primitive.SkinInfluences);
            Assert.Equal(4, influences.InfluencesPerVertex);
            var weights = Assert.IsAssignableFrom<IReadOnlyList<byte>>(influences.Granny2FourWeightBytes);
            var offset = vertex * 4;
            Span<int> joints = stackalloc int[4];
            Span<byte> bytes = stackalloc byte[4];
            for (var slot = 0; slot < 4; slot++)
            {
                joints[slot] = influences.JointIndices[offset + slot];
                bytes[slot] = weights[offset + slot];
            }
            return SceneGranny2SkinMath.TransformDirection(normal, joints, bytes, pose.GetSkinMatrices(skin).Span, token);
        }
        Assert.True(Matrix4x4.Invert(pose.WorldMatrices.Span[instance.NodeIndex], out var inverse));
        return Vector3.TransformNormal(normal, Matrix4x4.Transpose(inverse));
    }

    /// <summary>Compares measured directions in binary64 so Float32 dot rounding does not manufacture an angular error.</summary>
    internal static void CheckNormal(Vector3 expected, Vector3 actual, double limit)
    {
        var dot = (double)expected.X * actual.X + (double)expected.Y * actual.Y + (double)expected.Z * actual.Z;
        var first = (double)expected.X * expected.X + (double)expected.Y * expected.Y + (double)expected.Z * expected.Z;
        var second = (double)actual.X * actual.X + (double)actual.Y * actual.Y + (double)actual.Z * actual.Z;
        Assert.True(first > 0 && second > 0, "The retained normal direction must be defined.");
        Assert.InRange(Math.Acos(Math.Clamp(dot / Math.Sqrt(first * second), -1, 1)) * 180 / Math.PI, 0, limit);
    }

    /// <summary>Resolves actual retained output identities; helper insertion is never inferred from an original index.</summary>
    private static int OutputNode(JsonNode? native, int sourceNode)
    {
        if (native is null) return sourceNode;
        return Assert.Single(native["nodes"]!.AsArray().Concat(native["skinBindings"]!.AsArray())
            .Where(item => item!["sourceNode"]!.GetValue<int>() == sourceNode)
            .Select(item => item!["outputNode"]!.GetValue<int>()).Distinct());
    }

    /// <summary>Checks every original raw rest frame, clip control, normal amplitude and ordered skin lane in the saved GLB.</summary>
    private static JsonNode CheckRawGranny2Glb(ModelDocument source, ModelRoot graph)
    {
        var retained = graph.Extras["multitoolGranny2StaticSources"]!;
        Assert.Equal(3, retained["version"]!.GetValue<int>());
        Assert.Equal("sourceMetadataOnly", retained["execution"]!.GetValue<string>());
        Assert.Equal(source.Animations.Count, retained["sourceAnimationCount"]!.GetValue<int>());
        var bytes = graph.LogicalBufferViews[retained["binaryBufferView"]!.GetValue<int>()].Content.AsSpan();
        var nodes = retained["nodes"]!.AsArray();
        Assert.Equal(source.Nodes.Count(static node => node.Granny2Transform is not null), nodes.Count);
        foreach (var item in nodes)
        {
            var index = item!["sourceNode"]!.GetValue<int>();
            var frame = Assert.IsType<SceneGranny2Frame>(source.Nodes[index].Granny2Transform);
            Assert.Equal((int)frame.Components, item["components"]!.GetValue<int>());
            Assert.Equal(frame.Precision.ToString(), item["precision"]!.GetValue<string>());
            CheckBits(bytes, item["frameByteOffset"]!.GetValue<int>(), FrameValues(frame.Transform));
            if (item["helperNode"] is { } helper)
                Assert.Same(graph.LogicalNodes[helper.GetValue<int>()], graph.LogicalNodes[OutputNode(retained, index)].VisualParent);
        }
        var primitives = retained["primitives"]!.AsArray();
        Assert.Equal(source.Meshes.Sum(static mesh => mesh.Primitives.Count), primitives.Count);
        foreach (var item in primitives)
        {
            var primitive = source.Meshes[item!["sourceMesh"]!.GetValue<int>()].Primitives[item["sourcePrimitive"]!.GetValue<int>()];
            Assert.Equal(primitive.Vertices.Count, item["vertexCount"]!.GetValue<int>());
            CheckBits(bytes, item["normalByteOffset"]!.GetValue<int>(), primitive.Vertices.SelectMany(static vertex =>
                new[] { vertex.Normal.X, vertex.Normal.Y, vertex.Normal.Z }));
            if (primitive.SkinInfluences is not { } skin) continue;
            Assert.NotNull(skin.Granny2FourWeightBytes);
            Assert.Equal(4, item["influencesPerVertex"]!.GetValue<int>());
            var jointOffset = item["jointByteOffset"]!.GetValue<int>();
            var weightOffset = item["weightByteOffset"]!.GetValue<int>();
            for (var lane = 0; lane < skin.JointIndices.Count; lane++)
            {
                Assert.Equal(skin.JointIndices[lane], BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(jointOffset + lane * 4, 4)));
                Assert.Equal(skin.Granny2FourWeightBytes[lane], bytes[weightOffset + lane]);
            }
        }
        var clip = Assert.Single(retained["clips"]!.AsArray())!;
        Assert.Equal(0, clip["sourceAnimation"]!.GetValue<int>());
        Assert.Equal(0, clip["outputAnimation"]!.GetValue<int>());
        CheckBits(bytes, clip["durationByteOffset"]!.GetValue<int>(), [source.Animations[0].DurationSeconds!.Value]);
        var tracks = clip["tracks"]!.AsArray();
        Assert.Equal(source.Animations[0].MatrixTracks.Count, tracks.Count);
        foreach (var item in tracks)
        {
            var track = source.Animations[0].MatrixTracks[item!["sourceTrack"]!.GetValue<int>()];
            var raw = track.Granny2Srt!;
            Assert.Equal(track.NodeIndex, item["sourceNode"]!.GetValue<int>());
            Assert.Equal(OutputNode(retained, track.NodeIndex), item["outputNode"]!.GetValue<int>());
            Assert.Equal((int)raw.Components, item["components"]!.GetValue<int>());
            Assert.Equal(raw.BindingPrecision.ToString(), item["bindingPrecision"]!.GetValue<string>());
            Assert.Equal(raw.SamplingPrecision.ToString(), item["samplingPrecision"]!.GetValue<string>());
            Assert.Equal(raw.QuaternionMode.ToString(), item["quaternionMode"]!.GetValue<string>());
            CheckBits(bytes, item["bindFrameByteOffset"]!.GetValue<int>(), FrameValues(raw.BindFrame));
            CheckNativeCurve(bytes, raw.Translation, item["translation"]);
            CheckNativeCurve(bytes, raw.Rotation, item["rotation"]);
            var rows = item["scaleRows"]!.AsArray();
            Assert.Equal(raw.ScaleRows.Count, rows.Count);
            for (var row = 0; row < rows.Count; row++) CheckNativeCurve(bytes, raw.ScaleRows[row], rows[row]);
        }
        return retained;
    }

    /// <summary>Returns original frame scalars in the common raw metadata order without evaluating or normalizing them.</summary>
    internal static float[] FrameValues(SceneGrannySrt frame) =>
        [frame.Translation.X, frame.Translation.Y, frame.Translation.Z,
            frame.Rotation.X, frame.Rotation.Y, frame.Rotation.Z, frame.Rotation.W,
            frame.ScaleShear.M11, frame.ScaleShear.M12, frame.ScaleShear.M13,
            frame.ScaleShear.M21, frame.ScaleShear.M22, frame.ScaleShear.M23,
            frame.ScaleShear.M31, frame.ScaleShear.M32, frame.ScaleShear.M33];

    /// <summary>Checks the nonexecuting raw curve carrier without resampling or changing inactive components.</summary>
    private static void CheckNativeCurve(ReadOnlySpan<byte> bytes, SceneGrannyCurve? source, JsonNode? encoded)
    {
        if (source is null) { Assert.Null(encoded); return; }
        Assert.NotNull(encoded);
        Assert.Equal(source.Degree, encoded["degree"]!.GetValue<int>());
        Assert.Equal(source.ComponentCount, encoded["width"]!.GetValue<int>());
        Assert.Equal(source.ControlPointCount, encoded["controlCount"]!.GetValue<int>());
        Assert.Equal(source.KnotSelection.ToString(), encoded["knotSelection"]!.GetValue<string>());
        CheckBits(bytes, encoded["knotsByteOffset"]!.GetValue<int>(), source.Times);
        CheckBits(bytes, encoded["controlsByteOffset"]!.GetValue<int>(), source.ControlPoints);
        CheckBits(bytes, encoded["durationByteOffset"]!.GetValue<int>(), [source.CurveDurationSeconds]);
    }

    /// <summary>Checks exact little-endian Float32 payloads, including signed zeros and nonunit quaternions.</summary>
    private static void CheckBits(ReadOnlySpan<byte> bytes, int offset, IEnumerable<float> source)
    {
        foreach (var value in source)
        {
            Assert.Equal(BitConverter.SingleToInt32Bits(value), BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(offset, 4)));
            offset += 4;
        }
    }

    /// <summary>Evaluates the complete original document in its authored space, preserving native frames, curves and arithmetic.</summary>
    internal static ScenePoseEvaluator CreateEvaluator(ModelDocument source, CancellationToken token) =>
        ScenePoseEvaluator.CreateSourceSpace(source, token);

    /// <summary>Samples held endpoints and interior playback, then returns to an earlier time to catch accumulating deformation.</summary>
    internal static float[] SampleTimes(SceneAnimation clip)
    {
        var duration = Assert.IsType<float>(clip.DurationSeconds);
        return [0, duration * .25f, duration * .75f, duration, duration * .25f];
    }

    /// <summary>Evaluates all written skin attribute sets without applying the mesh's world placement a second time.</summary>
    private static void CheckGlbPositions(ScenePoseWorkspace pose, ModelRoot graph, Animation? clip,
        float seconds, ModelFidelityReport fidelity, JsonNode? native, CancellationToken token)
    {
        for (var instance = 0; instance < pose.Instances.Count; instance++)
        {
            var identity = pose.Instances[instance];
            var node = graph.LogicalNodes[OutputNode(native, identity.NodeIndex)];
            var primitiveIndex = identity.PrimitiveIndex;
            if (native is not null)
            {
                var mapping = Assert.Single(native["primitives"]!.AsArray(), item =>
                    item!["sourceMesh"]!.GetValue<int>() == identity.MeshIndex &&
                    item["sourcePrimitive"]!.GetValue<int>() == identity.PrimitiveIndex)!;
                primitiveIndex = mapping["outputPrimitive"]!.GetValue<int>();
                Assert.Equal(mapping["outputMesh"]!.GetValue<int>(), node.Mesh.LogicalIndex);
            }
            var primitive = node.Mesh.Primitives[primitiveIndex];
            var positions = primitive.GetVertexAccessor("POSITION").AsVector3Array();
            var expected = pose.GetWorldPositions(instance).Span;
            Assert.Equal(expected.Length, positions.Count);
            double limit;
            if (native is null)
            {
                var reason = identity.SkinIndex is null ? "node.rigid-world-positions-bounded" : "node.skinned-world-positions-bounded";
                var row = Assert.Single(fidelity.Rows, row => row.ReasonCode == reason && row.Target.Index == identity.NodeIndex);
                Assert.True(row.Bounds!.IsWithinLimit);
                Assert.Equal(.0005, row.Bounds.MaximumError);
                limit = Assert.IsType<double>(row.Bounds.ObservedError);
            }
            else limit = PhaseBound(fidelity, false, clip is not null, false);
            var normalLimit = native is null ? 0 : PhaseBound(fidelity, false, clip is not null, true);
            var normals = native is null ? null : primitive.GetVertexAccessor("NORMAL").AsVector3Array();
            var jointSets = new List<IList<Vector4>>();
            var weightSets = new List<IList<Vector4>>();
            for (var set = 0; primitive.VertexAccessors.ContainsKey("JOINTS_" + set.ToString(CultureInfo.InvariantCulture)); set++)
            {
                var suffix = set.ToString(CultureInfo.InvariantCulture);
                jointSets.Add(primitive.GetVertexAccessor("JOINTS_" + suffix).AsVector4Array());
                weightSets.Add(primitive.GetVertexAccessor("WEIGHTS_" + suffix).AsVector4Array());
            }
            if (identity.SkinIndex is not null) Assert.NotEmpty(jointSets);
            for (var vertex = 0; vertex < expected.Length; vertex++)
            {
                token.ThrowIfCancellationRequested();
                var actual = Vector3.Zero;
                var transform = clip is null ? node.WorldMatrix : node.GetWorldMatrix(clip, seconds);
                if (node.Skin is null)
                    actual = Vector3.Transform(positions[vertex], transform);
                else
                {
                    transform = default;
                    for (var set = 0; set < jointSets.Count; set++)
                    {
                        for (var slot = 0; slot < 4; slot++)
                        {
                            var (joint, inverseBind) = node.Skin.GetJoint((int)jointSets[set][vertex][slot]);
                            var world = clip is null ? joint.WorldMatrix : joint.GetWorldMatrix(clip, seconds);
                            actual += Vector3.Transform(positions[vertex], inverseBind * world) * weightSets[set][vertex][slot];
                            transform += (inverseBind * world) * weightSets[set][vertex][slot];
                        }
                    }
                }
                Assert.True(Vector3.Distance(expected[vertex], actual) <= limit,
                    string.Create(CultureInfo.InvariantCulture,
                        $"Node {identity.NodeIndex}, primitive {identity.PrimitiveIndex}, vertex {vertex}, t={seconds:R}: displacement {Vector3.Distance(expected[vertex], actual):R} exceeds {limit:R}."));
                if (normals is not null)
                {
                    Assert.True(Matrix4x4.Invert(transform, out var inverse));
                    CheckNormal(SourceNormal(pose, identity, vertex, token),
                        Vector3.TransformNormal(normals[vertex], Matrix4x4.Transpose(inverse)), normalLimit);
                }
            }
        }
    }

    /// <summary>Checks nonexecuting raw channels, original clip timing and exact native policy identities in the saved GLB.</summary>
    private static void CheckRawGlb(ModelDocument source, ModelRoot graph)
    {
        var extras = JsonNode.Parse(graph.GetJsonPreview())!["extras"]!;
        Assert.Null(extras["multitoolMatrixAnimations"]);
        var retained = extras["multitoolGrannySrtSources"]!;
        Assert.Equal("sourceMetadataOnly", retained["execution"]!.GetValue<string>());
        var clip = Assert.Single(retained["clips"]!.AsArray())!;
        Assert.Equal(0, clip["sourceAnimation"]!.GetValue<int>());
        Assert.Equal(0, clip["outputAnimation"]!.GetValue<int>());
        Assert.Equal(source.Animations[0].DurationSeconds, clip["durationSeconds"]!.GetValue<float>());
        var tracks = clip["tracks"]!.AsArray();
        Assert.Equal(source.Animations[0].MatrixTracks.Count, tracks.Count);
        for (var index = 0; index < tracks.Count; index++)
        {
            var original = source.Animations[0].MatrixTracks[index];
            var encoded = tracks[index]!;
            Assert.Equal(original.NodeIndex, encoded["node"]!.GetValue<int>());
            var raw = encoded["source"]!;
            Assert.Equal("GRANNY1_1_2B_PC53_DEFAULT", raw["policy"]!.GetValue<string>());
            var bind = original.GrannySrt!.BindFrame;
            float[] originalBind = [bind.Translation.X, bind.Translation.Y, bind.Translation.Z,
                bind.Rotation.X, bind.Rotation.Y, bind.Rotation.Z, bind.Rotation.W,
                bind.ScaleShear.M11, bind.ScaleShear.M12, bind.ScaleShear.M13,
                bind.ScaleShear.M21, bind.ScaleShear.M22, bind.ScaleShear.M23,
                bind.ScaleShear.M31, bind.ScaleShear.M32, bind.ScaleShear.M33];
            Assert.Equal(originalBind.Select(BitConverter.SingleToInt32Bits),
                graph.LogicalAccessors[raw["bind"]!.GetValue<int>()].AsScalarArray().Select(BitConverter.SingleToInt32Bits));
            CheckRawCurve(graph, original.GrannySrt.Translation, raw["translation"]);
            CheckRawCurve(graph, original.GrannySrt.Rotation, raw["rotation"]);
            var rows = raw["scaleRows"]?.AsArray();
            Assert.Equal(original.GrannySrt.ScaleRows.Count, rows?.Count ?? 0);
            for (var row = 0; row < original.GrannySrt.ScaleRows.Count; row++) CheckRawCurve(graph, original.GrannySrt.ScaleRows[row], rows![row]);
        }
        var hierarchy = extras["multitoolHierarchySources"]!;
        Assert.Equal("sourceMetadataOnly", hierarchy["execution"]!.GetValue<string>());
        foreach (var node in hierarchy["nodes"]!.AsArray())
        {
            var index = node!["sourceNode"]!.GetValue<int>();
            Assert.Equal(source.Nodes[index].WorldComposition.ToString(), node["worldComposition"]!.GetValue<string>());
        }
    }

    /// <summary>Compares stored binary scalar bits, retaining signed controls, knot selection and terminal duration.</summary>
    private static void CheckRawCurve(ModelRoot graph, SceneGrannyCurve? source, JsonNode? encoded)
    {
        if (source is null) { Assert.Null(encoded); return; }
        Assert.NotNull(encoded);
        Assert.Equal(source.Degree, encoded["degree"]!.GetValue<int>());
        Assert.Equal(source.ComponentCount, encoded["width"]!.GetValue<int>());
        Assert.Equal(source.KnotSelection.ToString(), encoded["knotSelection"]!.GetValue<string>());
        Assert.Equal(source.Times.Select(BitConverter.SingleToInt32Bits),
            graph.LogicalAccessors[encoded["input"]!.GetValue<int>()].AsScalarArray().Select(BitConverter.SingleToInt32Bits));
        Assert.Equal(source.ControlPoints.Select(BitConverter.SingleToInt32Bits),
            graph.LogicalAccessors[encoded["output"]!.GetValue<int>()].AsScalarArray().Select(BitConverter.SingleToInt32Bits));
        Assert.Equal(BitConverter.SingleToInt32Bits(source.CurveDurationSeconds), BitConverter.SingleToInt32Bits(
            Assert.Single(graph.LogicalAccessors[encoded["duration"]!.GetValue<int>()].AsScalarArray())));
    }
}
