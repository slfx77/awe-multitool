// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Formats.Granny;
using AweMultitool.Tests.Core.Formats.Mesh;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Media.IO;

namespace AweMultitool.Tests.Core.Formats.Level;

/// <summary>Exercises automatic level idle selection without replacing body geometry or weakening evidence checks.</summary>
public sealed class LevelGrannySceneBuilderTests(TestPaths paths)
{
    /// <summary>An unverified installation never selects a neighboring idle or turns on the model's own clip.</summary>
    [Fact]
    public void UnverifiedInstallationKeepsRestGeometryWithoutGuessingAnimation()
    {
        using var directory = new ModelExportTestDirectory();
        var grnDirectory = Path.Combine(directory.Root, "grn");
        Directory.CreateDirectory(grnDirectory);
        var modelPath = Path.Combine(grnDirectory, "jimmybase.grn");
        File.WriteAllBytes(Path.Combine(directory.Root, "Neutron2.exe"), [1, 2, 3]);
        var idlePath = Path.Combine(grnDirectory, "jimmyidle.grn");
        File.WriteAllBytes(idlePath, [4, 5, 6]);
        var ownClip = GrnScaleShearAnimationTests.Source(1, Matrix4x4.Identity, Matrix4x4.CreateScale(2));
        var model = GrnModelBuilderTests.BoneModel([GrnModelBuilderTests.BonePayload(0)], ownClip);
        var token = TestContext.Current.CancellationToken;
        var expected = Assert.IsType<ModelDocument>(GrnModelAppearanceBuilder.Build(model, "body",
            sourceIdentity: modelPath, cancellationToken: token));
        // An accidental neighboring-clip read would fail while this exclusive handle is held.
        using var unavailableClip = File.Open(idlePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var (scene, warning) = LevelGrannySceneBuilder.Build(model, modelPath, "body", null, token);
        Assert.Null(warning);
        var actual = Assert.IsType<ModelDocument>(scene);
        Assert.Empty(actual.Animations);
        Assert.Equal(modelPath, actual.SourceIdentity);
        AssertGeometryAndAppearance(expected, actual);
        Assert.False(File.Exists(modelPath));
    }

    /// <summary>Cancellation takes precedence over evidence access and never publishes a rest-pose fallback.</summary>
    [Fact]
    public void CancellationDoesNotBecomeAnIdleFallback()
    {
        using var directory = new ModelExportTestDirectory();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.Cancel();
        var model = GrnModelBuilderTests.BoneModel([GrnModelBuilderTests.BonePayload(0)]);
        var failure = Assert.Throws<OperationCanceledException>(() => LevelGrannySceneBuilder.Build(model,
            Path.Combine(directory.Root, "grn", "jimmybase.grn"), "body", null, cancellation.Token));
        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.False(Directory.Exists(directory.Root));
    }

    /// <summary>Invalid model transforms remain a model preparation failure rather than a successful empty result.</summary>
    [Fact]
    public void InvalidBodyPropagatesTheRestBuilderFailure()
    {
        using var directory = new ModelExportTestDirectory();
        var bone = GrnModelBuilderTests.BonePayload(0);
        BinaryPrimitives.WriteSingleLittleEndian(bone.AsSpan(4), float.NaN);
        var model = GrnModelBuilderTests.BoneModel([bone]);
        var path = Path.Combine(directory.Root, "grn", "jimmybase.grn");
        var token = TestContext.Current.CancellationToken;
        var expected = Record.Exception(() => GrnModelAppearanceBuilder.Build(model, "body",
            sourceIdentity: path, cancellationToken: token));
        Assert.NotNull(expected);
        var actual = Record.Exception(() => LevelGrannySceneBuilder.Build(model, path, "body", null, token));
        Assert.NotNull(actual);
        Assert.Equal(expected.GetType(), actual.GetType());
        Assert.Equal(expected.Message, actual.Message);
    }

    /// <summary>Actual verified bodies retain their appearance and every channel from the exact authored IDLE source.</summary>
    [CorpusFact]
    public void VerifiedIdleRetainsBodyAppearanceAndCompleteExplicitAnimation()
    {
        var build = paths.Build(AweGame.JimmyVsNegatron);
        Assert.SkipUnless(build is not null, "The Jimmy vs Negatron corpus is unavailable.");
        var token = TestContext.Current.CancellationToken;
        foreach (var actor in new[] { "jimmy", "cindy" })
        {
            var modelPath = build.File("grn/" + actor + "base.grn");
            var clipPath = build.File("grn/" + actor + "idle.grn");
            Assert.SkipUnless(modelPath is not null && clipPath is not null, "The registered body/idle pair is unavailable.");
            var bytes = SourceFileRead.ReadAllBytes(modelPath, GrannyModelLoader.MaximumSourceBytes, cancellationToken: token);
            var model = GrannyFile.Parse(bytes, Path.GetFileName(modelPath));
            var animation = GrannyFile.Parse(SourceFileRead.ReadAllBytes(clipPath,
                GrannyModelLoader.MaximumSourceBytes, cancellationToken: token), Path.GetFileName(clipPath));
            var textures = new GrannyTextureLibrary(build.InstalledDir);
            var expected = Assert.IsType<ModelDocument>(GrnModelAppearanceBuilder.Build(model, animation, actor,
                name => textures.Resolve(modelPath, name), Path.GetFullPath(modelPath), Path.GetFullPath(clipPath), cancellationToken: token));
            var (scene, warning) = LevelGrannySceneBuilder.Build(model, modelPath, actor,
                name => textures.Resolve(modelPath, name), token);
            Assert.Null(warning);
            var actual = Assert.IsType<ModelDocument>(scene);
            Assert.Equal(Path.GetFullPath(modelPath), actual.SourceIdentity);
            Assert.Equal(Path.GetFullPath(clipPath), JsonNode.Parse(actual.ExtrasJson!)!["aweAnimationSource"]!.GetValue<string>());
            AssertGeometryAndAppearance(expected, actual);
            AssertAnimation(expected, actual);
            var expectedPose = Pose(expected, .5f, token);
            Assert.Equal(expectedPose, Pose(actual, .5f, token));
            Array.Fill(bytes, (byte)0);
            Assert.Equal(expectedPose, Pose(actual, .5f, token));
            Assert.Equal(Pose(expected, 0, token), Pose(actual, 0, token));
        }
    }

    /// <summary>Missing, corrupt and channel-less automatic clips keep valid bodies and provide an explicit warning.</summary>
    [CorpusFact]
    public void UnusableVerifiedIdleReturnsRestPoseAndWarning()
    {
        var build = paths.Build(AweGame.JimmyVsNegatron);
        Assert.SkipUnless(build is not null, "The Jimmy vs Negatron corpus is unavailable.");
        var corpusModelPath = build.File("grn/jimmybase.grn");
        Assert.SkipUnless(corpusModelPath is not null, "The registered body is unavailable.");
        var token = TestContext.Current.CancellationToken;
        var binding = GamClassTable.FindVerifiedIdleForModel(corpusModelPath, cancellationToken: token);
        Assert.NotNull(binding);
        using var directory = new ModelExportTestDirectory();
        var grnDirectory = Path.Combine(directory.Root, "grn");
        Directory.CreateDirectory(grnDirectory);
        // Copy only the 1.3 MiB evidence executable into an isolated disposable fixture; corpus files remain untouched.
        File.Copy(binding.ExecutablePath, Path.Combine(directory.Root, binding.Executable));
        var modelPath = Path.Combine(grnDirectory, "jimmybase.grn");
        var clipPath = Path.Combine(grnDirectory, binding.Registration.File);
        var model = GrnModelBuilderTests.BoneModel([GrnModelBuilderTests.BonePayload(0)]);
        var expected = Assert.IsType<ModelDocument>(GrnModelAppearanceBuilder.Build(model, "body",
            sourceIdentity: modelPath, cancellationToken: token));
        byte[]?[] clips = [null, [1, 2, 3], GrannyModelSourceFixture.Encode(model)];
        foreach (var bytes in clips)
        {
            token.ThrowIfCancellationRequested();
            if (bytes is not null) File.WriteAllBytes(clipPath, bytes);
            var (scene, warning) = LevelGrannySceneBuilder.Build(model, modelPath, "body", null, token);
            Assert.NotNull(warning);
            Assert.Contains(binding.Registration.File, warning, StringComparison.Ordinal);
            Assert.Contains("rest pose", warning, StringComparison.Ordinal);
            var actual = Assert.IsType<ModelDocument>(scene);
            Assert.Empty(actual.Animations);
            AssertGeometryAndAppearance(expected, actual);
            Assert.False(File.Exists(modelPath));
            if (bytes is not null)
            {
                using var exclusive = File.Open(clipPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                Assert.True(exclusive.CanWrite);
            }
        }
    }

    /// <summary>Compares drawable content, complete skin palettes, materials and image bytes independently of animation selection.</summary>
    private static void AssertGeometryAndAppearance(ModelDocument expected, ModelDocument actual)
    {
        Assert.Equal(expected.Meshes.Count, actual.Meshes.Count);
        for (var mesh = 0; mesh < expected.Meshes.Count; mesh++)
        {
            Assert.Equal(expected.Meshes[mesh].Primitives.Count, actual.Meshes[mesh].Primitives.Count);
            for (var primitive = 0; primitive < expected.Meshes[mesh].Primitives.Count; primitive++)
            {
                var left = expected.Meshes[mesh].Primitives[primitive];
                var right = actual.Meshes[mesh].Primitives[primitive];
                Assert.Equal(left.Vertices, right.Vertices);
                Assert.Equal(left.Indices, right.Indices);
                Assert.Equal(left.MaterialIndex, right.MaterialIndex);
                Assert.Equal(left.SkinInfluences!.JointIndices, right.SkinInfluences!.JointIndices);
                Assert.Equal(left.SkinInfluences.Weights, right.SkinInfluences.Weights);
            }
        }
        Assert.Equal(expected.Skins.Count, actual.Skins.Count);
        for (var index = 0; index < expected.Skins.Count; index++)
        {
            Assert.Equal(expected.Skins[index].JointNodeIndices, actual.Skins[index].JointNodeIndices);
            Assert.Equal(expected.Skins[index].InverseBindMatrices, actual.Skins[index].InverseBindMatrices);
        }
        Assert.Equal(expected.Materials.Count, actual.Materials.Count);
        for (var index = 0; index < expected.Materials.Count; index++)
        {
            Assert.Equal(expected.Materials[index].BaseColor, actual.Materials[index].BaseColor);
            Assert.Equal(expected.Materials[index].Texture, actual.Materials[index].Texture);
            Assert.Equal(expected.Materials[index].AlphaMode, actual.Materials[index].AlphaMode);
        }
        Assert.Equal(expected.Samplers, actual.Samplers);
        Assert.Equal(expected.Images.Count, actual.Images.Count);
        for (var index = 0; index < expected.Images.Count; index++)
            Assert.Equal(expected.Images[index].CopyContent(), actual.Images[index].CopyContent());
    }

    /// <summary>Compares all retained transform and matrix channels with an explicitly selected source preparation.</summary>
    private static void AssertAnimation(ModelDocument expected, ModelDocument actual)
    {
        Assert.NotEmpty(actual.Animations);
        Assert.Equal(expected.Animations.Count, actual.Animations.Count);
        for (var index = 0; index < expected.Animations.Count; index++)
        {
            var left = expected.Animations[index];
            var right = actual.Animations[index];
            Assert.Equal(left.Name, right.Name);
            Assert.Equal(left.DurationSeconds, right.DurationSeconds);
            Assert.Equal(left.TransformTracks.Count, right.TransformTracks.Count);
            for (var track = 0; track < left.TransformTracks.Count; track++)
            {
                Assert.Equal(left.TransformTracks[track].NodeIndex, right.TransformTracks[track].NodeIndex);
                Assert.Equal(left.TransformTracks[track].Property, right.TransformTracks[track].Property);
                Assert.Equal(left.TransformTracks[track].Interpolation, right.TransformTracks[track].Interpolation);
                Assert.Equal(left.TransformTracks[track].Times, right.TransformTracks[track].Times);
                Assert.Equal(left.TransformTracks[track].Values, right.TransformTracks[track].Values);
            }
            Assert.Equal(left.MatrixTracks.Count, right.MatrixTracks.Count);
            for (var track = 0; track < left.MatrixTracks.Count; track++)
            {
                Assert.Equal(left.MatrixTracks[track].NodeIndex, right.MatrixTracks[track].NodeIndex);
                Assert.Equal(left.MatrixTracks[track].Interpolation, right.MatrixTracks[track].Interpolation);
                Assert.Equal(left.MatrixTracks[track].Times, right.MatrixTracks[track].Times);
                Assert.Equal(left.MatrixTracks[track].Matrices, right.MatrixTracks[track].Matrices);
            }
        }
    }

    /// <summary>Samples actual skinned world positions through Shared's existing clock-independent evaluator.</summary>
    private static Vector3[] Pose(ModelDocument scene, float seconds, CancellationToken cancellationToken)
    {
        var evaluator = new ScenePoseEvaluator(scene, cancellationToken);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, cancellationToken);
        evaluator.EvaluateClip(pose, 0, seconds, cancellationToken);
        return Enumerable.Range(0, pose.Instances.Count)
            .SelectMany(index => pose.GetWorldPositions(index).ToArray()).ToArray();
    }
}
