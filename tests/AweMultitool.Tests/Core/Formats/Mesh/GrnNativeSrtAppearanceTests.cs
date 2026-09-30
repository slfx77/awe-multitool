// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Connects retained native observations to the actual Granny parser and owned AWE appearance adapter.</summary>
public sealed class GrnNativeSrtAppearanceTests
{
    /// <summary>Exact controlled sources retain raw curves and reproduce all twelve captured target transforms.</summary>
    /// <remarks>
    /// The explicit fixture remains external. Evidence covers the default Granny 1.2b full-weight route with an
    /// identity source parent; the additional Y-up assertion checks application presentation, not a native capture.
    /// It does not establish native skinning arithmetic, arbitrary parent chains, blending or another runtime revision.
    /// </remarks>
    [Fact(Explicit = true)]
    public void ActualParsedAppearanceRetainsNativeSrtAndCapturedTargetMatrices()
    {
        var directory = Environment.GetEnvironmentVariable("AWT_GRANNY1_ORACLE_EVIDENCE")
            ?? throw new InvalidOperationException("Set AWT_GRANNY1_ORACLE_EVIDENCE to the retained Granny1Abi20260929 evidence directory.");
        using var capturesDocument = ReadEvidence(directory, "rt-world-corrected.json",
            "610af1a4c609559b8f0390213b545c876f84fd0577ca1df40c42d758f4559ee0");
        using var inputsDocument = ReadEvidence(directory, "rt-controlled-inputs.json",
            "2dafc08c8a072288d44e69cefda2a7ac943be169aee2f57bf8cc39ba9345f2a7");
        using var identitiesDocument = ReadEvidence(directory, "rt-source-identities.json",
            "754a4143d3bdebc220732fbec91116a08bd54180666214dd2467b3d0cd24dd44");
        var modelIdentity = identitiesDocument.RootElement.GetProperty("jimmybase");
        var inputs = inputsDocument.RootElement.EnumerateArray().ToArray();
        var captures = capturesDocument.RootElement.EnumerateArray().ToArray();
        Assert.Equal(2, captures.Length);
        var observed = 0;
        foreach (var capture in captures)
        {
            TestContext.Current.CancellationToken.ThrowIfCancellationRequested();
            var input = Assert.Single(inputs, candidate => candidate.GetProperty("name").GetString() ==
                capture.GetProperty("name").GetString());
            Assert.Equal("d1b4b5912c7e32d354157a0d510a6af0728e7e3e7665bd637e5387d884c9f4dc",
                capture.GetProperty("runtimeSha256").GetString());
            Assert.True(capture.GetProperty("zeroDeltaFlush").GetBoolean());
            Assert.Equal(modelIdentity.GetProperty("sha256").GetString(), capture.GetProperty("modelSha256").GetString());
            Assert.Equal(input.GetProperty("sha256").GetString(), capture.GetProperty("animationSha256").GetString());
            var modelBytes = ReadInput(modelIdentity);
            var animationBytes = ReadInput(input);
            var model = GrannyFile.Parse(modelBytes, "jimmybase.grn");
            var animation = GrannyFile.Parse(animationBytes, "controlled.grn");
            var boneCount = model.Body!.OfCode(0x0506).Count();
            var identities = Assert.IsType<GrnSkeletonIdentityMap>(GrnSkeletonIdentityMap.Read(model.Body, boneCount));
            var bone = input.GetProperty("modelBoneIndex").GetInt32();
            Assert.Equal(input.GetProperty("authoredName").GetString(), identities.BoneNames[bone]);
            Assert.Equal(input.GetProperty("modelObjectId").GetUInt32(), identities.BoneObjectIds[bone]);
            var rawBone = Assert.Single(modelIdentity.GetProperty("bones").EnumerateArray(),
                candidate => candidate.GetProperty("boneIndex").GetInt32() == bone);
            Assert.Equal(0, rawBone.GetProperty("parent").GetInt32());

            var scene = Assert.IsType<ModelDocument>(GrnModelAppearanceBuilder.Build(model, animation, "controlled",
                sourceIdentity: modelIdentity.GetProperty("sha256").GetString(),
                animationSourceIdentity: input.GetProperty("sha256").GetString(),
                cancellationToken: TestContext.Current.CancellationToken));
            var skin = Assert.Single(scene.Skins);
            var joint = skin.JointNodeIndices[bone];
            Assert.Equal(boneCount + bone, joint);
            Assert.Equal(Matrix4x4.Identity, scene.Nodes[bone].LocalTransform);
            Assert.Contains(joint, scene.Nodes[bone].Children);
            var clip = Assert.Single(scene.Animations);
            var track = Assert.Single(clip.MatrixTracks, candidate => candidate.NodeIndex == joint);
            var curve = Assert.IsType<SceneGranny1SrtCurve>(track.GrannySrt);
            Assert.Empty(track.Times);
            Assert.Empty(track.Matrices);
            Assert.DoesNotContain(clip.TransformTracks, candidate => candidate.NodeIndex == bone || candidate.NodeIndex == joint);
            AssertRawCurve(input, "positions", 3, curve.Translation);
            AssertRawCurve(input, "orientations", 4, curve.Rotation);
            var rawOrientation = Values(rawBone, "orientation");
            var bind = new SceneGrannySrt(new Vector3(Values(rawBone, "position")),
                new Quaternion(rawOrientation[0], rawOrientation[1], rawOrientation[2], rawOrientation[3]),
                Matrix4x4.Transpose(Matrix(Values(rawBone, "scaleShear"), Vector3.Zero)));
            Assert.Equal(FrameBits(bind), FrameBits(curve.BindFrame));

            // The source parent is identity, so this inverse is independent of the external presentation basis.
            var bindLocal = SceneGrannySrtMath.ToLocalMatrix(bind);
            Assert.Equal(bindLocal, scene.Nodes[joint].LocalTransform);
            Assert.True(SceneAffineTransform.TryInvert(bindLocal, out var inverseBind));
            Assert.Equal(inverseBind, skin.InverseBindMatrices[bone]);
            Assert.Equal(modelIdentity.GetProperty("sha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(modelBytes)));
            Assert.Equal(input.GetProperty("sha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(animationBytes)));
            Array.Clear(modelBytes);
            Array.Clear(animationBytes);

            var yup = Assert.Single(scene.Nodes, node => node.Name == "yup");
            var evaluator = new ScenePoseEvaluator(scene, TestContext.Current.CancellationToken);
            var workspace = evaluator.CreateWorkspace(scene.DefaultSceneIndex, TestContext.Current.CancellationToken);
            var samples = capture.GetProperty("samples").EnumerateArray().ToArray();
            var targetSamples = samples.Where(sample => sample.GetProperty("Local").GetBoolean() &&
                sample.GetProperty("Bone").GetInt32() == bone).ToArray();
            Assert.Equal(6, targetSamples.Length);
            foreach (var local in targetSamples)
            {
                Assert.Equal(0x9001f, local.GetProperty("FloatingControl").GetInt32());
                var world = MatchingWorld(samples, local, bone);
                var rootWorld = MatchingWorld(samples, local, 0);
                Assert.True(world.GetProperty("FullMatrixFinite").GetBoolean());
                Assert.Equal(Matrix4x4.Identity, Matrix(Values(rootWorld, "FullMatrix"), new Vector3(Values(rootWorld, "Position"))));
                var time = local.GetProperty("NativeTime").GetSingle();
                var expected = Matrix(Values(world, "FullMatrix"), new Vector3(Values(world, "Position")));
                var actual = curve.Sample(time, TestContext.Current.CancellationToken);
                Assert.Equal(MatrixBits(expected), MatrixBits(actual));
                var frame = curve.SampleFrame(time, TestContext.Current.CancellationToken);
                var orientation = Values(local, "Orientation");
                Assert.Equal(new Vector3(Values(local, "Position")), frame.Translation);
                Assert.Equal(new Quaternion(orientation[0], orientation[1], orientation[2], orientation[3]), frame.Rotation);
                Assert.Equal(Matrix(Values(local, "ScaleShear"), Vector3.Zero), frame.ScaleShear);
                evaluator.EvaluateClip(workspace, 0, time, TestContext.Current.CancellationToken);
                Assert.Equal(SceneGrannySrtMath.ComposeWorld(expected, yup.LocalTransform), workspace.WorldMatrices.Span[joint]);
                observed++;
            }
            evaluator.EvaluateClip(workspace, 0, 0, TestContext.Current.CancellationToken);
            var first = MatchingWorld(samples, targetSamples[0], bone);
            var firstMatrix = Matrix(Values(first, "FullMatrix"), new Vector3(Values(first, "Position")));
            Assert.Equal(SceneGrannySrtMath.ComposeWorld(firstMatrix, yup.LocalTransform), workspace.WorldMatrices.Span[joint]);
        }
        Assert.Equal(12, observed);
    }

    /// <summary>Checks a complete immutable retained evidence file before interpreting it.</summary>
    /// <param name="directory">The explicitly supplied local evidence directory.</param>
    /// <param name="name">The existing evidence file name.</param>
    /// <param name="hash">Its independently recorded SHA256.</param>
    /// <returns>The owned verified JSON document.</returns>
    private static JsonDocument ReadEvidence(string directory, string name, string hash)
    {
        var bytes = File.ReadAllBytes(Path.Combine(directory, name));
        Assert.Equal(hash, Convert.ToHexStringLower(SHA256.HashData(bytes)));
        return JsonDocument.Parse(bytes);
    }

    /// <summary>Reads only an exact original model or controlled animation identified by the verified receipt.</summary>
    /// <param name="identity">The original path and expected complete input hash.</param>
    /// <returns>Private source bytes for the actual production parser.</returns>
    private static byte[] ReadInput(JsonElement identity)
    {
        var bytes = File.ReadAllBytes(identity.GetProperty("path").GetString()!);
        Assert.Equal(identity.GetProperty("sha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(bytes)));
        return bytes;
    }

    /// <summary>Checks untouched degree, knot and control bits instead of a normalized or baked projection.</summary>
    /// <param name="input">The original controlled-source specification.</param>
    /// <param name="property">The position or orientation control field.</param>
    /// <param name="width">The original channel width.</param>
    /// <param name="actual">The actual adapter's retained channel.</param>
    private static void AssertRawCurve(JsonElement input, string property, int width, SceneGrannyCurve? actual)
    {
        Assert.NotNull(actual);
        Assert.Equal(input.GetProperty("degree").GetInt32(), actual.Degree);
        Assert.Equal(width, actual.ComponentCount);
        Assert.Equal(Values(input, "times").Select(BitConverter.SingleToInt32Bits), actual.Times.Select(BitConverter.SingleToInt32Bits));
        Assert.Equal(input.GetProperty(property).EnumerateArray().SelectMany(static row => row.EnumerateArray())
            .Select(static lane => BitConverter.SingleToInt32Bits(lane.GetSingle())), actual.ControlPoints.Select(BitConverter.SingleToInt32Bits));
    }

    /// <summary>Finds the original world observation for the same requested instant and exact source bone.</summary>
    /// <param name="samples">All independent native observations for this input.</param>
    /// <param name="local">The paired local observation.</param>
    /// <param name="bone">The exact model bone index.</param>
    /// <returns>The unique original native world observation.</returns>
    private static JsonElement MatchingWorld(JsonElement[] samples, JsonElement local, int bone) =>
        Assert.Single(samples, sample => !sample.GetProperty("Local").GetBoolean() &&
            sample.GetProperty("Bone").GetInt32() == bone &&
            sample.GetProperty("Time").GetRawText() == local.GetProperty("Time").GetRawText());

    /// <summary>Reads retained Float32 numeric lanes without changing their order.</summary>
    /// <param name="owner">The original evidence object.</param>
    /// <param name="property">The exact field containing scalar lanes.</param>
    /// <returns>The original Float32 values.</returns>
    private static float[] Values(JsonElement owner, string property) => owner.GetProperty(property)
        .EnumerateArray().Select(static value => value.GetSingle()).ToArray();

    /// <summary>Places row-vector observation lanes into their original affine matrix.</summary>
    /// <param name="values">Nine row-packed matrix lanes.</param>
    /// <param name="position">The separately recorded translation.</param>
    /// <returns>The complete affine matrix without decomposition.</returns>
    private static Matrix4x4 Matrix(float[] values, Vector3 position) => new(values[0], values[1], values[2], 0,
        values[3], values[4], values[5], 0, values[6], values[7], values[8], 0, position.X, position.Y, position.Z, 1);

    /// <summary>Retains all original bind bits, including signed zero and quaternion amplitude.</summary>
    /// <param name="frame">The original or retained frame.</param>
    /// <returns>The sixteen exact component bit patterns.</returns>
    private static IEnumerable<int> FrameBits(SceneGrannySrt frame) => new[]
    {
        frame.Translation.X, frame.Translation.Y, frame.Translation.Z,
        frame.Rotation.X, frame.Rotation.Y, frame.Rotation.Z, frame.Rotation.W,
        frame.ScaleShear.M11, frame.ScaleShear.M12, frame.ScaleShear.M13,
        frame.ScaleShear.M21, frame.ScaleShear.M22, frame.ScaleShear.M23,
        frame.ScaleShear.M31, frame.ScaleShear.M32, frame.ScaleShear.M33
    }.Select(BitConverter.SingleToInt32Bits);

    /// <summary>Compares actual geometry and translation stores, leaving only the fixed affine border implicit.</summary>
    /// <param name="value">The observed or evaluated affine matrix.</param>
    /// <returns>The twelve exact geometry and position bit patterns.</returns>
    private static IEnumerable<int> MatrixBits(Matrix4x4 value) => new[]
    {
        value.M11, value.M12, value.M13, value.M21, value.M22, value.M23,
        value.M31, value.M32, value.M33, value.M41, value.M42, value.M43
    }.Select(BitConverter.SingleToInt32Bits);
}
