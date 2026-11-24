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
using Slfx77.Multitool.Media.Models.Import;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Exercises independent registered writers against real production-prepared character and idle sources.</summary>
/// <remarks>These explicit corpus cases require the named installed builds. Blender additionally requires
/// MULTITOOL_BLENDER_PATH. A present but unsupported source fails with its actual writer reason; it is not skipped.
/// Pose comparisons qualify these retained samples against Shared's prepared source evaluator, not a new game-runtime oracle.
/// A saved GLB is posed by Shared's own importer and evaluator, the reread of the writer's saved-pose check; SharpGLTF reads
/// only its structure, because its runtime sampler does not scale CUBICSPLINE tangents by the key interval.</remarks>
public sealed class GrannyCorpusWriterAdoptionTests(TestPaths paths)
{
    /// <summary>The position limit of the removed proof rows, kept where the writer now reports a phase as not measured.</summary>
    internal const double IndependentPositionLimit = .0005;

    /// <summary>The angular limit of the removed proof rows, kept where the writer now reports normals as not measured.</summary>
    internal const double IndependentNormalDegrees = .1;

    /// <summary>The native carriers the public GLB import would restore in place of the standard channels.</summary>
    private static readonly string[] NativeCarriers =
        ["multitoolMatrixAnimations", "multitoolNodeMatrices", "multitoolPresentationAnimations", "multitoolTransformBases"];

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
        if (format == "glb")
        {
            CheckGlb(document, output, result.Fidelity, granny1, token);
        }
        else
        {
            await GrannyCorpusBlenderReadback.CheckAsync(document, output, blender!, temporary.Root, result.Fidelity, token);
        }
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
    private static void CheckGlb(ModelDocument source, string output, ModelFidelityReport fidelity, bool granny1,
        CancellationToken token)
    {
        var graph = ModelRoot.Load(output);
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
        // Both generations publish the measured saved-pose row. A raw Granny 2 file also keeps its three rest rows and is held
        // to them and to that row's limit. Granny 1 draws keep their own node rows for rest; a clip whose Granny 1 tracks were
        // lowered by measured deviation has no node bound (the rows then read "-partly-bounded"), so every clip instant is
        // held to the saved-pose row's limit, which the writer measured over its own dense schedule. A node whose rest bound
        // the writer cannot prove within 0.5 mm reads "-unproved" with no bound; the writer then measures the saved rest pose
        // in geometry/saved-rest-position, and that draw is held to its limit at rest.
        var savedPoseLimit = SavedPoseLimit(fidelity);
        var savedRestLimit = SavedRestLimit(fidelity);
        double? restLimit = null;
        double? normalLimit = null;
        double? clipLimit = granny1 ? savedPoseLimit : null;
        double? clipNormalLimit = null;
        if (native is not null)
        {
            restLimit = StaticBound(fidelity, "transform/granny2-static-position", .0005);
            normalLimit = StaticBound(fidelity, "transform/granny2-static-normal", .1);
            RequireStaticNormalLength(fidelity);
            clipLimit = savedPoseLimit;
            // The writer reports clip normals as not measured; the test keeps the old proof rows' 0.1 degree limit as an
            // independent check of the saved file. Granny 1 keeps no normal check, as before.
            clipNormalLimit = IndependentNormalDegrees;
        }
        var saved = ReadSaved(graph, File.ReadAllBytes(output), token);
        var savedPose = saved.CreateWorkspace(saved.Document.DefaultSceneIndex, token);
        var evaluator = CreateEvaluator(source, token);
        var pose = evaluator.CreateWorkspace(source.DefaultSceneIndex, token);
        evaluator.EvaluateRest(pose, token);
        saved.EvaluateRest(savedPose, token);
        CheckGlbPositions(pose, savedPose, 0, restLimit, normalLimit, fidelity, native, savedRestLimit, token);
        foreach (var seconds in SampleTimes(originalClip))
        {
            token.ThrowIfCancellationRequested();
            evaluator.EvaluateClip(pose, 0, seconds, token);
            saved.EvaluateClip(savedPose, 0, seconds, token);
            CheckGlbPositions(pose, savedPose, seconds, clipLimit, clipNormalLimit, fidelity, native, null, token);
        }
    }

    /// <summary>Requires the writer's measured saved-pose row within its limit and returns that published limit.</summary>
    /// <remarks>ModelGlbSavedPoseFidelity.Measured replaces the planned document row once the writer has reread its staged
    /// file: Approximated "animation.saved-pose-measured" within 0.5 mm times the export scale, Degraded beyond it. Its
    /// observed error is the worst vertex over the writer's own schedule (every key time and 32 equal steps between adjacent
    /// ones), which need not contain the instants sampled here, so it bounds nothing at those instants; the published limit
    /// does. No slack is added: this comparison poses the same saved file with the same evaluators as the writer's, and the
    /// test allows no rounding margin anywhere else.</remarks>
    private static double SavedPoseLimit(ModelFidelityReport report)
    {
        var row = Assert.Single(report.Rows, static row => row.FeatureId == "animation/saved-pose-position");
        Assert.Equal(SceneElementKind.Document, row.Target.Kind);
        Assert.True(row.Outcome == ModelFidelityOutcome.Approximated && row.ReasonCode == "animation.saved-pose-measured",
            $"{row.Outcome} {row.ReasonCode}: {row.Description}");
        Assert.NotNull(row.Bounds);
        Assert.True(row.Bounds.IsWithinLimit);
        Assert.Equal(.0005, row.Bounds.MaximumError);
        return row.Bounds.MaximumError;
    }

    /// <summary>Requires the writer's measured rest-pose row within its limit when it is published and returns that limit.</summary>
    /// <remarks>ModelGlbSavedRestFidelity: planned only when the hierarchy proof leaves a node unproved at rest, then measured
    /// at write time by rereading the staged file at rest, Approximated "geometry.saved-rest-measured" within 0.5 mm times the
    /// export scale and Degraded beyond it. Null when the writer proved every rest bound and published no such row.</remarks>
    private static double? SavedRestLimit(ModelFidelityReport report)
    {
        var row = report.Rows.SingleOrDefault(static row => row.FeatureId == "geometry/saved-rest-position");
        if (row is null) return null;
        Assert.Equal(SceneElementKind.Document, row.Target.Kind);
        Assert.True(row.Outcome == ModelFidelityOutcome.Approximated && row.ReasonCode == "geometry.saved-rest-measured",
            $"{row.Outcome} {row.ReasonCode}: {row.Description}");
        Assert.NotNull(row.Bounds);
        Assert.True(row.Bounds.IsWithinLimit);
        Assert.Equal(.0005, row.Bounds.MaximumError);
        return row.Bounds.MaximumError;
    }

    /// <summary>Requires one completed rest row of a raw Granny 2 GLB under its unchanged allowance and returns its enclosure.</summary>
    /// <remarks>ModelGltfGranny2StaticMeasurement.Rows publishes the position (0.5 mm times the export scale) and normal
    /// direction (0.1 degree) rows on the document, Approximated within their limits. Their observed values are complete rest
    /// bounds under the writer's declared binary32 destination arithmetic, not samples, so they bound the reread rest pose as
    /// they bounded the earlier reading.</remarks>
    private static double StaticBound(ModelFidelityReport report, string feature, double limit)
    {
        var row = Assert.Single(report.Rows, row => row.FeatureId == feature && row.Target.Kind == SceneElementKind.Document);
        Assert.Equal(ModelFidelityOutcome.Approximated, row.Outcome);
        Assert.NotNull(row.Bounds);
        Assert.True(row.Bounds.IsWithinLimit);
        Assert.Equal(limit, row.Bounds.MaximumError);
        return Assert.IsType<double>(row.Bounds.ObservedError);
    }

    /// <summary>Requires the raw rest normal-length row in the outcome its observed change decides; it bounds no position.</summary>
    /// <remarks>ModelGltfGranny2StaticMeasurement.Rows: a zero allowance, Degraded when any raw normal length changed toward
    /// unit length and Converted otherwise.</remarks>
    private static void RequireStaticNormalLength(ModelFidelityReport report)
    {
        var row = Assert.Single(report.Rows, static row => row.FeatureId == "transform/granny2-static-normal-length" &&
            row.Target.Kind == SceneElementKind.Document);
        Assert.NotNull(row.Bounds);
        Assert.Equal(0d, row.Bounds.MaximumError);
        var change = Assert.IsType<double>(row.Bounds.ObservedError);
        Assert.Equal(change > 0 ? ModelFidelityOutcome.Degraded : ModelFidelityOutcome.Converted, row.Outcome);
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

    /// <summary>Poses the saved GLB through Shared's importer and evaluator in the form the writer's saved-pose check uses.</summary>
    /// <remarks>The writer rereads its staged file through the importer's standard channels only, an option internal to
    /// Shared. For a file without the native animation and node carriers the public import reads exactly that document, so
    /// their absence is required first; the reread is then held to the writer's standard-form conditions and evaluated by the
    /// same retained-geometry, source-coordinate factory. Its channel sampler scales CUBICSPLINE tangents by the key interval
    /// as glTF requires.</remarks>
    private static ScenePoseEvaluator ReadSaved(ModelRoot graph, byte[] bytes, CancellationToken token)
    {
        foreach (var carrier in NativeCarriers)
        {
            Assert.Null(graph.Extras?[carrier]);
        }
        var document = SceneGlbImporter.Read(bytes, "saved", cancellationToken: token);
        Assert.All(document.Nodes, static node =>
        {
            Assert.Null(node.Granny2Transform);
            Assert.Equal(SceneWorldComposition.Standard, node.WorldComposition);
        });
        var clip = Assert.Single(document.Animations);
        Assert.Empty(clip.MatrixTracks);
        Assert.Empty(clip.TransformBases);
        Assert.Null(clip.Clock);
        return ScenePoseEvaluator.CreateRetainingSourceGeometry(document, true, token);
    }

    /// <summary>Compares every source draw with its saved draw after both are posed at the same rest or clip instant.</summary>
    /// <param name="pose">The source pose.</param><param name="saved">The saved file's pose at the same instant.</param>
    /// <param name="seconds">The clip time named in a failure; zero at rest.</param>
    /// <param name="phaseLimit">A phase's position bound: a raw Granny 2 phase's, or a Granny 1 clip instant's saved-pose limit;
    /// null for Granny 1 rest, whose draws use their own node rows.</param>
    /// <param name="normalLimit">A raw Granny 2 phase's normal limit; null for Granny 1, which has no normal check.</param>
    /// <param name="fidelity">The completed write report.</param><param name="native">The raw Granny 2 carrier, or null.</param>
    /// <param name="restRowLimit">At Granny 1 rest, the writer's measured rest-pose limit for a draw whose node row reads
    /// "-unproved"; null when no rest-pose row is published, and for clips.</param>
    /// <param name="token">Cancels the vertex traversal.</param>
    /// <remarks>Both poses stay in source coordinates, as before this reread: AssertPrepared requires one metre per unit with
    /// source +Y up and the export scale is one, so the writer's coordinate parent moves no vertex. A skinned saved draw is
    /// posed from its written palette alone, without its mesh node's placement, as glTF requires.</remarks>
    private static void CheckGlbPositions(ScenePoseWorkspace pose, ScenePoseWorkspace saved, float seconds,
        double? phaseLimit, double? normalLimit, ModelFidelityReport fidelity, JsonNode? native, double? restRowLimit,
        CancellationToken token)
    {
        for (var instance = 0; instance < pose.Instances.Count; instance++)
        {
            var identity = pose.Instances[instance];
            var outputNode = OutputNode(native, identity.NodeIndex);
            var primitiveIndex = identity.PrimitiveIndex;
            int? outputMesh = null;
            if (native is not null)
            {
                var mapping = Assert.Single(native["primitives"]!.AsArray(), item =>
                    item!["sourceMesh"]!.GetValue<int>() == identity.MeshIndex &&
                    item["sourcePrimitive"]!.GetValue<int>() == identity.PrimitiveIndex)!;
                primitiveIndex = mapping["outputPrimitive"]!.GetValue<int>();
                outputMesh = mapping["outputMesh"]!.GetValue<int>();
            }
            var match = Assert.Single(Enumerable.Range(0, saved.Instances.Count), index =>
                saved.Instances[index].NodeIndex == outputNode && saved.Instances[index].PrimitiveIndex == primitiveIndex);
            var written = saved.Instances[match];
            if (outputMesh is { } mesh)
            {
                Assert.Equal(mesh, written.MeshIndex);
            }
            if (identity.SkinIndex is not null)
            {
                Assert.NotNull(written.SkinIndex);
            }
            var expected = pose.GetWorldPositions(instance).Span;
            var actual = saved.GetWorldPositions(match).Span;
            Assert.Equal(expected.Length, actual.Length);
            double limit;
            if (native is null && phaseLimit is null)
            {
                var (feature, reason) = identity.SkinIndex is null
                    ? ("transform/rigid-world-positions", "node.rigid-world-positions")
                    : ("transform/skinned-world-positions", "node.skinned-world-positions");
                // "-bounded" covers rest and every clip; "-partly-bounded" covers rest and the clips whose tracks certified;
                // "-unproved" states a bound beyond 0.5 mm, and the writer's measured rest-pose row holds that draw instead.
                var row = Assert.Single(fidelity.Rows, row => row.FeatureId == feature &&
                    (row.ReasonCode == reason + "-bounded" || row.ReasonCode == reason + "-partly-bounded" ||
                     row.ReasonCode == reason + "-unproved") &&
                    row.Target.Kind == SceneElementKind.Node && row.Target.Index == identity.NodeIndex);
                if (row.ReasonCode == reason + "-unproved")
                {
                    Assert.Equal(ModelFidelityOutcome.Metadata, row.Outcome);
                    Assert.Null(row.Bounds);
                    limit = restRowLimit ?? throw new InvalidOperationException(
                        $"Node {identity.NodeIndex} has no rest bound and the writer published no measured rest-pose row.");
                }
                else
                {
                    Assert.Equal(ModelFidelityOutcome.Approximated, row.Outcome);
                    Assert.True(row.Bounds!.IsWithinLimit);
                    Assert.Equal(.0005, row.Bounds.MaximumError);
                    limit = Assert.IsType<double>(row.Bounds.ObservedError);
                }
            }
            else
            {
                limit = phaseLimit ?? throw new ArgumentNullException(nameof(phaseLimit));
            }
            for (var vertex = 0; vertex < expected.Length; vertex++)
            {
                token.ThrowIfCancellationRequested();
                Assert.True(Vector3.Distance(expected[vertex], actual[vertex]) <= limit,
                    string.Create(CultureInfo.InvariantCulture,
                        $"Node {identity.NodeIndex}, primitive {identity.PrimitiveIndex}, vertex {vertex}, t={seconds:R}: displacement {Vector3.Distance(expected[vertex], actual[vertex]):R} exceeds {limit:R}."));
                if (normalLimit is { } angle)
                {
                    CheckNormal(SourceNormal(pose, identity, vertex, token), SavedNormal(saved, written, vertex), angle);
                }
            }
        }
    }

    /// <summary>Transports one saved authored normal by the saved pose's own matrices, as a glTF reader does.</summary>
    /// <remarks>
    ///     Morph normal displacements are added first (glTF applies morph targets before skinning). A skinned draw then
    ///     blends each written joint's own inverse transpose by its weight, the rule glTF readers use for skinned normals
    ///     and the one the writer's animation/saved-pose-normal row measures; an unskinned draw uses its node's world
    ///     matrix, inverted and transposed. Inverting the blended joint matrix instead differs from the source's own
    ///     forward rule by up to about one degree on vertices shared by joints that rotate relative to each other, which
    ///     says nothing about the file.
    /// </remarks>
    private static Vector3 SavedNormal(ScenePoseWorkspace saved, ScenePoseInstance instance, int vertex)
    {
        var primitive = saved.Document.Meshes[instance.MeshIndex].Primitives[instance.PrimitiveIndex];
        var normal = primitive.Vertices[vertex].Normal;
        var morph = saved.GetMorphWeights(instance.NodeIndex).Span;
        for (var target = 0; target < Math.Min(morph.Length, primitive.MorphTargets.Count); target++)
        {
            if (primitive.MorphTargets[target].NormalDeltas is { } deltas)
            {
                normal += deltas[vertex] * morph[target];
            }
        }
        if (instance.SkinIndex is not { } skin)
        {
            Assert.True(Matrix4x4.Invert(saved.WorldMatrices.Span[instance.NodeIndex], out var inverse));
            return Vector3.TransformNormal(normal, Matrix4x4.Transpose(inverse));
        }
        var influences = Assert.IsType<SceneSkinInfluences>(primitive.SkinInfluences);
        var palette = saved.GetSkinMatrices(skin).Span;
        var result = Vector3.Zero;
        for (var slot = 0; slot < influences.InfluencesPerVertex; slot++)
        {
            var offset = vertex * influences.InfluencesPerVertex + slot;
            if (influences.Weights[offset] == 0)
            {
                continue;
            }
            Assert.True(Matrix4x4.Invert(palette[influences.JointIndices[offset]], out var jointInverse));
            result += Vector3.TransformNormal(normal, Matrix4x4.Transpose(jointInverse)) * influences.Weights[offset];
        }
        return result;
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
