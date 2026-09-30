// SPDX-License-Identifier: 0BSD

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
    [InlineData(AweGame.LightsCameraPants, "Models/NewsReporter/reporter_model.GR2", "Models/NewsReporter/reporter_idle1.GR2", "glb")]
    [InlineData(AweGame.JimmyVsNegatron, "grn/jimmybase.grn", "grn/jimmyidle.grn", "blend")]
    [InlineData(AweGame.JimmyVsNegatron, "grn/cindybase.grn", "grn/cindyidle.grn", "blend")]
    [InlineData(AweGame.LightsCameraPants, "Models/NewsReporter/reporter_model.GR2", "Models/NewsReporter/reporter_idle1.GR2", "blend")]
    public async Task RegisteredWriterPreservesMeasuredCharacterPair(AweGame game, string modelPath,
        string animationPath, string format)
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
        else await GrannyCorpusBlenderReadback.CheckAsync(document, output, blender!, temporary.Root, token);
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
            Assert.NotEmpty(clip.TransformTracks);
            Assert.DoesNotContain(clip.MatrixTracks, static track => track.GrannySrt is not null);
        }
    }

    /// <summary>Retains actual node/palette identities and checks every output vertex at rest and repeated out-of-order clip samples.</summary>
    private static void CheckGlb(ModelDocument source, ModelRoot graph, ModelFidelityReport fidelity, bool granny1,
        CancellationToken token)
    {
        var originalClip = Assert.Single(source.Animations);
        var clip = Assert.Single(graph.LogicalAnimations);
        Assert.Equal(originalClip.Name, clip.Name);
        Assert.Equal(source.Skins.Count, graph.LogicalSkins.Count);
        for (var skin = 0; skin < source.Skins.Count; skin++)
        {
            var original = source.Skins[skin];
            var encoded = graph.LogicalSkins[skin];
            Assert.Equal(original.JointNodeIndices.Count, encoded.JointsCount);
            for (var joint = 0; joint < encoded.JointsCount; joint++)
            {
                var pair = encoded.GetJoint(joint);
                Assert.Equal(original.JointNodeIndices[joint], pair.Joint.LogicalIndex);
                Assert.Equal(original.InverseBindMatrices[joint], pair.InverseBindMatrix);
            }
        }
        if (granny1) CheckRawGlb(source, graph);
        var evaluator = CreateEvaluator(source, token);
        var pose = evaluator.CreateWorkspace(source.DefaultSceneIndex, token);
        evaluator.EvaluateRest(pose, token);
        CheckGlbPositions(pose, graph, null, 0, fidelity, granny1);
        foreach (var seconds in SampleTimes(originalClip))
        {
            token.ThrowIfCancellationRequested();
            evaluator.EvaluateClip(pose, 0, seconds, token);
            CheckGlbPositions(pose, graph, clip, seconds, fidelity, granny1);
        }
    }

    /// <summary>Projects only interpretation metadata out of the legacy evaluator; original nodes, controls and skinning stay intact.</summary>
    internal static ScenePoseEvaluator CreateEvaluator(ModelDocument source, CancellationToken token) =>
        new(new ModelDocument(source.SourceFormat, source.Name, source.Scenes, source.Nodes, source.Meshes,
            source.Materials, source.Images, source.Samplers, source.Animations, source.DefaultSceneIndex,
            skins: source.Skins), token);

    /// <summary>Samples held endpoints and interior playback, then returns to an earlier time to catch accumulating deformation.</summary>
    internal static float[] SampleTimes(SceneAnimation clip)
    {
        var duration = Assert.IsType<float>(clip.DurationSeconds);
        return [0, duration * .25f, duration * .75f, duration, duration * .25f];
    }

    /// <summary>Evaluates all written skin attribute sets without applying the mesh's world placement a second time.</summary>
    private static void CheckGlbPositions(ScenePoseWorkspace pose, ModelRoot graph, Animation? clip,
        float seconds, ModelFidelityReport fidelity, bool certified)
    {
        for (var instance = 0; instance < pose.Instances.Count; instance++)
        {
            var identity = pose.Instances[instance];
            var node = graph.LogicalNodes[identity.NodeIndex];
            var primitive = node.Mesh.Primitives[identity.PrimitiveIndex];
            var positions = primitive.GetVertexAccessor("POSITION").AsVector3Array();
            var expected = pose.GetWorldPositions(instance).Span;
            Assert.Equal(expected.Length, positions.Count);
            var limit = .0005;
            if (certified)
            {
                var reason = identity.SkinIndex is null ? "node.rigid-world-positions-bounded" : "node.skinned-world-positions-bounded";
                var row = Assert.Single(fidelity.Rows, row => row.ReasonCode == reason && row.Target.Index == identity.NodeIndex);
                Assert.True(row.Bounds!.IsWithinLimit);
                Assert.Equal(.0005, row.Bounds.MaximumError);
                limit = Assert.IsType<double>(row.Bounds.ObservedError);
            }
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
                var actual = Vector3.Zero;
                if (node.Skin is null)
                    actual = Vector3.Transform(positions[vertex], clip is null ? node.WorldMatrix : node.GetWorldMatrix(clip, seconds));
                else
                {
                    for (var set = 0; set < jointSets.Count; set++)
                    {
                        for (var slot = 0; slot < 4; slot++)
                        {
                            var (joint, inverseBind) = node.Skin.GetJoint((int)jointSets[set][vertex][slot]);
                            var world = clip is null ? joint.WorldMatrix : joint.GetWorldMatrix(clip, seconds);
                            actual += Vector3.Transform(positions[vertex], inverseBind * world) * weightSets[set][vertex][slot];
                        }
                    }
                }
                Assert.True(Vector3.Distance(expected[vertex], actual) <= limit,
                    string.Create(CultureInfo.InvariantCulture,
                        $"Node {identity.NodeIndex}, primitive {identity.PrimitiveIndex}, vertex {vertex}, t={seconds:R}: displacement {Vector3.Distance(expected[vertex], actual):R} exceeds {limit:R}."));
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
