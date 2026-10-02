// SPDX-License-Identifier: 0BSD

using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;
using Slfx77.Multitool.Media.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Compares the current registered reader's Reporter source with an independently retained game-DLL capture.</summary>
/// <remarks>Set AWT_LCP_NATIVE_VERTEX_CAPTURE to the original LcpNativeVertex03/samples.json. The capture
/// supplies expected values only; no captured frame or vertex constructs the evaluated document. Exact source
/// and sampled-frame checks qualify PC24 observations under the reader's PC53-binding/PC24-sampling policy.
/// Post-Y-up mesh differences are diagnostics, not bitwise parity or an export certificate. Unlit materials
/// retain exact original normal checks but have no evaluated-normal diagnostic under the production policy. PC53 output rows,
/// eight rigid attachments, original triangle topology and unsampled playback remain outside this gate.</remarks>
public sealed class Granny2NativeReaderCorpusTests(TestPaths paths, ITestOutputHelper output)
{
    private const string CaptureHash = "54c36f90a6e8e39f7928429e25aca7f3a3aadf95762f5e259bb844dcd31e82ad";
    private const string DllHash = "bf8352a753a7b769faa3fdd4b10ed1b95bf5de2b5432ff5c097a7d87bfb6fb33";
    private const string ModelHash = "5075c22256bb07187ac2fdbb7b12f9bd950a12b2bd79dfd029b06f034288aa28";
    private const string AnimationHash = "e4fa9174e0b83e9537cc04a4e9466e49d9dbb586c9e8187e59ce7acf59bde08d";
    private const int VertexCount = 1395;
    private const int BoneCount = 42;

    /// <summary>Checks raw reader values and rest/0/.5 local frames, then measures every original Reporter point and normal.</summary>
    [CorpusFact]
    public async Task CurrentReaderMatchesCapturedReporterSourceAndPc24Frames()
    {
        var token = TestContext.Current.CancellationToken;
        var capturePath = Environment.GetEnvironmentVariable("AWT_LCP_NATIVE_VERTEX_CAPTURE");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(capturePath), "Set AWT_LCP_NATIVE_VERTEX_CAPTURE to the retained native capture.");
        Assert.True(Path.IsPathFullyQualified(capturePath!) && File.Exists(capturePath));
        Assert.InRange(new FileInfo(capturePath!).Length, 1, 16 * 1024 * 1024);
        var captureBytes = await File.ReadAllBytesAsync(capturePath!, token);
        Assert.Equal(CaptureHash, Convert.ToHexStringLower(SHA256.HashData(captureBytes)));
        using var capture = JsonDocument.Parse(Encoding.UTF8.GetString(captureBytes).TrimStart('\uFEFF'));
        var root = capture.RootElement;
        Assert.Equal("lcp-native-vertex-v1", root.GetProperty("schema").GetString());
        Assert.Equal("vertex-deformation-completed", root.GetProperty("status").GetString());
        Assert.True(root.GetProperty("inputHashesRetained").GetBoolean());
        Assert.True(root.GetProperty("sourceUnchanged").GetBoolean());
        var inputs = root.GetProperty("inputs");
        Assert.Equal(3, inputs.GetArrayLength());
        Assert.Equal(DllHash, inputs[0].GetProperty("sha256").GetString());
        Assert.Equal(ModelHash, inputs[1].GetProperty("sha256").GetString());
        Assert.Equal(AnimationHash, inputs[2].GetProperty("sha256").GetString());
        output.WriteLine($"Native capture SHA256={CaptureHash}; DLL SHA256={DllHash}");
        output.WriteLine($"Model SHA256={ModelHash}; animation SHA256={AnimationHash}");

        var build = paths.Build(AweGame.LightsCameraPants);
        Assert.SkipUnless(build is not null, "The Lights Camera Pants corpus build is not staged.");
        var model = build.File("Models/NewsReporter/reporter_model.GR2");
        var animation = build.File("Models/NewsReporter/reporter_idle1.GR2");
        Assert.SkipUnless(model is not null && animation is not null, "The original Reporter model/idle pair is not staged.");
        await CheckFileHashAsync(model, ModelHash, token);
        await CheckFileHashAsync(animation, AnimationHash, token);
        var document = await ReadAsync(build, model, animation, token);
        CheckReadProvenance(document);
        var data = root.GetProperty("vertices");
        CheckCaptureDomain(data);
        var meshIndex = Assert.Single(Enumerable.Range(0, document.Meshes.Count),
            index => document.Meshes[index].Name == "reporter");
        var skin = Assert.Single(document.Skins);
        Assert.Equal(BoneCount, skin.JointNodeIndices.Count);
        var clip = Assert.Single(document.Animations);
        Assert.Equal(data.GetProperty("durationBits").GetInt32(), BitConverter.SingleToInt32Bits(clip.DurationSeconds!.Value));
        Assert.Empty(clip.TransformTracks);
        var exact = new ExactLanes();
        CheckSource(document, meshIndex, skin, data, exact, token);

        var evaluator = ScenePoseEvaluator.CreateSourceSpace(document, token);
        var pose = evaluator.CreateWorkspace(document.DefaultSceneIndex, token);
        var normalEvaluator = new SceneNormalEvaluator(document, cancellationToken: token);
        var normals = normalEvaluator.CreateWorkspace(pose, token);
        Assert.Same(document, evaluator.Document);
        Assert.Same(document, normalEvaluator.Document);
        var instances = Enumerable.Range(0, pose.Instances.Count)
            .Where(index => pose.Instances[index].MeshIndex == meshIndex).ToArray();
        Assert.Equal(document.Meshes[meshIndex].Primitives.Count, instances.Length);
        Assert.NotEmpty(instances);
        var parents = Parents(document);
        var rootBone = skin.JointNodeIndices[0];
        Assert.True(parents[rootBone] >= 0);
        var outerNode = parents[rootBone];
        var tracks = clip.MatrixTracks.ToDictionary(static track => track.NodeIndex);
        Assert.All(tracks.Values, static track =>
        {
            var curve = Assert.IsType<SceneGranny2SrtCurve>(track.Granny2Srt);
            Assert.Equal(SceneGranny2Precision.Pc53, curve.BindingPrecision);
            Assert.Equal(SceneGranny2Precision.Pc24, curve.SamplingPrecision);
        });
        output.WriteLine("Exact gate: source fields and 17 local-frame lanes. Reader policy: PC53 binding, PC24 rest/sampling. PC53 captured outputs are not qualified.");
        var samples = data.GetProperty("samples");
        for (var sample = 0; sample < 3; sample++)
        {
            token.ThrowIfCancellationRequested();
            var row = samples[sample];
            var rest = sample == 0;
            Assert.Equal("PC24", row.GetProperty("precision").GetString());
            Assert.Equal(rest ? "rest-no-control" : "controlled", row.GetProperty("mode").GetString());
            Assert.Equal(sample == 2 ? 1056964608 : 0, row.GetProperty("timeBits").GetInt32());
            var seconds = BitConverter.Int32BitsToSingle(row.GetProperty("timeBits").GetInt32());
            if (rest) evaluator.EvaluateRest(pose, token);
            else evaluator.EvaluateClip(pose, 0, seconds, token);
            normalEvaluator.Evaluate(pose, normals, token);
            for (var bone = 0; bone < BoneCount; bone++)
            {
                var node = skin.JointNodeIndices[bone];
                var frame = document.Nodes[node].Granny2Transform!.Value;
                if (!rest && tracks.TryGetValue(node, out var track))
                {
                    var clock = clip.Clock?.Map(seconds) ?? seconds;
                    clock = track.Clock?.Map(clock) ?? clock;
                    frame = track.Granny2Srt!.SampleFrame(clock, token);
                }
                exact.Check(row.GetProperty("localTransforms")[bone].GetProperty("transformBits"), FrameBits(frame),
                    $"sample {sample}, bone {bone}, local frame");
                exact.Check(MatrixBits(frame.ToLocalMatrix(token)), MatrixBits(pose.LocalMatrices.Span[node]),
                    $"sample {sample}, bone {bone}, evaluator local matrix");
            }
            MeasureOutput(row, pose, normals, instances, pose.WorldMatrices.Span[outerNode], sample, token);
        }
        output.WriteLine($"Exact source/frame lanes={exact.Count}; differing lanes={exact.Differences}");
        Assert.True(exact.Differences == 0, string.Join(Environment.NewLine, exact.Examples));
    }

    /// <summary>Uses the same explicit external-animation source option as the registered conversion workflow, then retires all readers.</summary>
    private static async Task<ModelDocument> ReadAsync(CorpusBuild build, string model, string animation, CancellationToken token)
    {
        await using var source = new FolderAssetSource(build.InstalledDir);
        var input = ModelWorkflow.CreateFileInput(source, build.InstalledDir, model);
        var clip = ModelWorkflow.CreateFileInput(source, build.InstalledDir, animation);
        var readerOptions = new Dictionary<string, string>
        {
            [GrannyModelSourceOptions.AnimationSourceOption] = "./" + clip.Source.Reference.Path
        };
        var request = ModelWorkflow.CreateConversionRequest([input],
            Path.Combine(Path.GetTempPath(), "awt-native-reader-unused.glb"), new ModelConvertOptions(),
            1, null, readerOptions, token);
        await using var stream = await input.Source.OpenReadAsync(token);
        await using var cache = new AseModelReadCache();
        var reader = ModelWorkflow.CreateReaders().GetReader("awt.gr2");
        var read = reader.Read(input.Source, new ModelReadContext(input.Source, stream, cache,
            ModelNativeDetail.Full, request.AppOptions), token);
        Assert.Equal(input.Source.Reference.ToString(), read.Document.SourceIdentity);
        Assert.Contains(read.Document.NativeStates, state => state.Kind == "awt.granny.source" &&
            state.SourceLocation?.AssetReference == clip.Source.Reference);
        return read.Document;
    }

    /// <summary>Requires both current source files to match the original native input identity before parsing.</summary>
    private static async Task CheckFileHashAsync(string path, string expected, CancellationToken token)
    {
        await using var stream = File.OpenRead(path);
        Assert.Equal(expected, Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, token)));
    }

    /// <summary>Checks the reader's same-read fingerprints so a changed input cannot pass a pre-read hash alone.</summary>
    private static void CheckReadProvenance(ModelDocument document)
    {
        Assert.Equal(ModelHash, document.SourceProvenance!.Sha256);
        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var state in document.NativeStates.Where(static state => state.Kind == "awt.granny.source"))
        {
            using var payload = JsonDocument.Parse(state.PayloadJson);
            hashes.Add(payload.RootElement.GetProperty("role").GetString()!, payload.RootElement.GetProperty("sha256").GetString()!);
        }
        Assert.Equal(ModelHash, hashes["model"]);
        Assert.Equal(AnimationHash, hashes["animation"]);
    }

    /// <summary>Restricts the comparison to the completed original Reporter aligned four-weight capture.</summary>
    private static void CheckCaptureDomain(JsonElement data)
    {
        Assert.Equal(VertexCount, data.GetProperty("vertexCount").GetInt32());
        Assert.Equal(BoneCount, data.GetProperty("boneCount").GetInt32());
        Assert.Equal(9, data.GetProperty("sourceModelMeshCount").GetInt32());
        Assert.Equal(0, data.GetProperty("selectedMeshBindingIndex").GetInt32());
        Assert.Equal(1, data.GetProperty("actorRootCount").GetInt32());
        Assert.Equal(6, data.GetProperty("sampleCount").GetInt32());
        Assert.Equal(6, data.GetProperty("samples").GetArrayLength());
        Assert.Equal(40, data.GetProperty("sourceStride").GetInt32());
        Assert.Equal(32, data.GetProperty("outputStride").GetInt32());
        Assert.Equal(0x48d0, data.GetProperty("selectedDeformer").GetProperty("mappedFunctionRva").GetInt32());
        Assert.Equal(MatrixBits(Matrix4x4.Identity), Ints(data.GetProperty("actorRoots")[0].GetProperty("matrixBits")));
    }

    /// <summary>Checks all original rest lanes, inverse binds, hierarchy, source vertices and ordered mapped raw weights.</summary>
    private static void CheckSource(ModelDocument document, int meshIndex, SceneSkin skin, JsonElement data,
        ExactLanes exact, CancellationToken token)
    {
        var parents = Parents(document);
        var rests = data.GetProperty("sourceRestFrames");
        Assert.Equal(BoneCount, rests.GetArrayLength());
        using var names = JsonDocument.Parse(skin.ExtrasJson!);
        for (var bone = 0; bone < BoneCount; bone++)
        {
            token.ThrowIfCancellationRequested();
            var rest = rests[bone];
            var nodeIndex = skin.JointNodeIndices[bone];
            var node = document.Nodes[nodeIndex];
            var frame = Assert.IsType<SceneGranny2Frame>(node.Granny2Transform);
            Assert.Equal(SceneGranny2Precision.Pc24, frame.Precision);
            Assert.Equal(bone, rest.GetProperty("boneIndex").GetInt32());
            Assert.Equal(rest.GetProperty("boneName").GetString(), names.RootElement.GetProperty("aweJointNames")[bone].GetString());
            using var identity = JsonDocument.Parse(node.ExtrasJson!);
            var sourceBone = identity.RootElement.GetProperty("aweGr2Bone");
            Assert.Equal(0, sourceBone.GetProperty("model").GetInt32());
            Assert.Equal(bone, sourceBone.GetProperty("bone").GetInt32());
            var parent = rest.GetProperty("parentIndex").GetInt32();
            Assert.Equal(parent, sourceBone.GetProperty("sourceParent").GetInt32());
            if (parent >= 0) Assert.Equal(skin.JointNodeIndices[parent], parents[nodeIndex]);
            exact.Check(rest.GetProperty("transformBits"), FrameBits(frame), $"source bone {bone}, rest frame");
            exact.Check(rest.GetProperty("inverseBind4x4Bits"), MatrixBits(skin.InverseBindMatrices[bone]), $"source bone {bone}, inverse bind");
        }
        var mapping = Ints(data.GetProperty("bindingToBoneMap"));
        Assert.Equal(BoneCount, mapping.Length);
        var source = data.GetProperty("sourceVertices");
        Assert.Equal(VertexCount, source.GetArrayLength());
        foreach (var primitive in document.Meshes[meshIndex].Primitives)
        {
            Assert.Equal(VertexCount, primitive.Vertices.Count);
            var influences = Assert.IsType<SceneSkinInfluences>(primitive.SkinInfluences);
            Assert.Equal(4, influences.InfluencesPerVertex);
            var weights = Assert.IsAssignableFrom<IReadOnlyList<byte>>(influences.Granny2FourWeightBytes);
            for (var vertex = 0; vertex < VertexCount; vertex++)
            {
                token.ThrowIfCancellationRequested();
                var original = source[vertex];
                Assert.Equal(vertex, original.GetProperty("vertexIndex").GetInt32());
                var raw = Convert.FromBase64String(original.GetProperty("rawRecordBase64").GetString()!);
                Assert.Equal(40, raw.Length);
                var actual = primitive.Vertices[vertex];
                exact.Check(RawBits(raw, 0, 3), VectorBits(actual.Position), $"vertex {vertex}, position");
                exact.Check(RawBits(raw, 20, 3), VectorBits(actual.Normal), $"vertex {vertex}, normal");
                exact.Check(RawBits(raw, 32, 2), [BitConverter.SingleToInt32Bits(actual.TexCoord.X),
                    BitConverter.SingleToInt32Bits(actual.TexCoord.Y)], $"vertex {vertex}, UV");
                for (var slot = 0; slot < 4; slot++)
                {
                    Assert.Equal(raw[12 + slot], weights[vertex * 4 + slot]);
                    Assert.Equal(mapping[raw[16 + slot]], influences.JointIndices[vertex * 4 + slot]);
                }
            }
        }
    }

    /// <summary>Reports all output differences after the reader's actual outer presentation matrix, without inventing a parity allowance.</summary>
    private void MeasureOutput(JsonElement row, ScenePoseWorkspace pose, SceneNormalWorkspace normals, int[] instances,
        Matrix4x4 outer, int sample, CancellationToken token)
    {
        var expected = Ints(row.GetProperty("outputFloat32Bits"));
        Assert.Equal(VertexCount * 8, expected.Length);
        double maximumPosition = 0, maximumNormal = 0, maximumLength = 0;
        var positionVertex = -1;
        var normalVertex = -1;
        var normalPrimitives = 0;
        var unlitPrimitives = 0;
        foreach (var instance in instances)
        {
            Assert.Equal(0, pose.Instances[instance].SkinIndex);
            var status = normals.GetStatus(instance);
            Assert.True(status is SceneNormalStatus.Defined or SceneNormalStatus.Unlit,
                $"Unexpected normal diagnostic for instance {instance}: {status}.");
            if (status == SceneNormalStatus.Unlit)
            {
                var identity = pose.Instances[instance];
                var primitive = pose.Document.Meshes[identity.MeshIndex].Primitives[identity.PrimitiveIndex];
                Assert.True(primitive.MaterialIndex is { } material && pose.Document.Materials[material].Unlit);
                unlitPrimitives++;
            }
            else normalPrimitives++;
            var positions = pose.GetWorldPositions(instance).Span;
            var directions = normals.GetWorldNormals(instance).Span;
            Assert.Equal(VertexCount, positions.Length);
            Assert.Equal(VertexCount, directions.Length);
            for (var vertex = 0; vertex < VertexCount; vertex++)
            {
                token.ThrowIfCancellationRequested();
                var point = Vector3.Transform(ReadVector(expected, vertex * 8), outer);
                var positionError = Distance(point, positions[vertex]);
                Assert.True(double.IsFinite(positionError));
                if (positionError > maximumPosition) { maximumPosition = positionError; positionVertex = vertex; }
                if (status == SceneNormalStatus.Unlit) continue;
                var normal = Vector3.TransformNormal(ReadVector(expected, vertex * 8 + 3), outer);
                var normalError = Distance(normal, directions[vertex]);
                Assert.True(double.IsFinite(normalError));
                if (normalError > maximumNormal) { maximumNormal = normalError; normalVertex = vertex; }
                maximumLength = Math.Max(maximumLength, Math.Abs(Distance(normal, Vector3.Zero) - Distance(directions[vertex], Vector3.Zero)));
            }
        }
        output.WriteLine($"PC24 sample {sample}: {instances.Length} original primitives x {VertexCount} vertices; post-Y-up diagnostic maximum position={maximumPosition:R} at vertex {positionVertex}. No numerical mesh-parity acceptance is asserted.");
        if (normalPrimitives > 0)
            output.WriteLine($"Evaluated normal diagnostics for {normalPrimitives} primitives: maximum normal-vector={maximumNormal:R} at vertex {normalVertex}, normal-length={maximumLength:R}.");
        if (unlitPrimitives > 0)
            output.WriteLine($"Evaluated normal diagnostics unavailable for {unlitPrimitives} original unlit primitives: production normal evaluation bypasses their normals. Exact original source-normal checks remain required.");
    }

    /// <summary>Maps actual immutable hierarchy edges without changing the presentation or source document.</summary>
    private static int[] Parents(ModelDocument source)
    {
        var parents = Enumerable.Repeat(-1, source.Nodes.Count).ToArray();
        for (var parent = 0; parent < source.Nodes.Count; parent++)
            foreach (var child in source.Nodes[parent].Children) parents[child] = parent;
        return parents;
    }

    /// <summary>Retains raw native field order, including inactive frame fields and scale/shear column layout.</summary>
    private static int[] FrameBits(SceneGranny2Frame frame)
    {
        var value = frame.Transform;
        return [(int)frame.Components, ..new[] { value.Translation.X, value.Translation.Y, value.Translation.Z,
            value.Rotation.X, value.Rotation.Y, value.Rotation.Z, value.Rotation.W,
            value.ScaleShear.M11, value.ScaleShear.M21, value.ScaleShear.M31,
            value.ScaleShear.M12, value.ScaleShear.M22, value.ScaleShear.M32,
            value.ScaleShear.M13, value.ScaleShear.M23, value.ScaleShear.M33 }.Select(BitConverter.SingleToInt32Bits)];
    }

    /// <summary>Reads exact retained Float32 bit lanes.</summary>
    private static int[] Ints(JsonElement values) => values.EnumerateArray().Select(static value => value.GetInt32()).ToArray();
    /// <summary>Reads original little-endian raw vertex fields without floating-point conversion.</summary>
    private static int[] RawBits(byte[] bytes, int offset, int count) => Enumerable.Range(0, count)
        .Select(index => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset + index * 4, 4))).ToArray();
    /// <summary>Retains signed zeros and every stored vector bit.</summary>
    private static int[] VectorBits(Vector3 value) => [BitConverter.SingleToInt32Bits(value.X),
        BitConverter.SingleToInt32Bits(value.Y), BitConverter.SingleToInt32Bits(value.Z)];
    /// <summary>Retains the original row-major matrix field order.</summary>
    private static int[] MatrixBits(Matrix4x4 value) => new[] { value.M11, value.M12, value.M13, value.M14,
        value.M21, value.M22, value.M23, value.M24, value.M31, value.M32, value.M33, value.M34,
        value.M41, value.M42, value.M43, value.M44 }.Select(BitConverter.SingleToInt32Bits).ToArray();
    /// <summary>Reads expected captured vectors without constructing managed source data.</summary>
    private static Vector3 ReadVector(int[] values, int offset) => new(BitConverter.Int32BitsToSingle(values[offset]),
        BitConverter.Int32BitsToSingle(values[offset + 1]), BitConverter.Int32BitsToSingle(values[offset + 2]));
    /// <summary>Measures binary64 Euclidean differences without changing the source Float32 values.</summary>
    private static double Distance(Vector3 first, Vector3 second) => Math.Sqrt(
        Math.Pow((double)first.X - second.X, 2) + Math.Pow((double)first.Y - second.Y, 2) + Math.Pow((double)first.Z - second.Z, 2));

    /// <summary>Accumulates exact-stage diagnostics so the complete mesh measurements survive a local-frame mismatch.</summary>
    private sealed class ExactLanes
    {
        internal int Count { get; private set; }
        internal int Differences { get; private set; }
        internal List<string> Examples { get; } = [];

        internal void Check(JsonElement expected, int[] actual, string context) => Check(Ints(expected), actual, context);

        internal void Check(int[] expected, int[] actual, string context)
        {
            Assert.Equal(expected.Length, actual.Length);
            for (var lane = 0; lane < expected.Length; lane++)
            {
                Count++;
                if (expected[lane] == actual[lane]) continue;
                Differences++;
                if (Examples.Count < 12)
                    Examples.Add($"{context}, lane {lane}: expected 0x{unchecked((uint)expected[lane]):x8}, actual 0x{unchecked((uint)actual[lane]):x8}");
            }
        }
    }
}
