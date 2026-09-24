using System.Numerics;
using System.Text.Json;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Corpus gates for explicit, exact-name Granny 2 animation attachment and export.</summary>
public sealed class Gr2AnimationIntegrationTests(TestPaths paths)
{
    [CorpusFact]
    public void SnackRemainsStaticByDefaultAndAnimatesOnlyWhenExplicitlyPaired()
    {
        var tree = LoadTree(
            AweGame.ScoobyDoo2,
            "Models/Items/snack_model.GR2");

        var still = Gr2ModelBuilder.Build(tree, "snack_model");
        Assert.NotNull(still);
        Assert.Empty(still.SkeletalAnimations);

        var animated = Gr2ModelBuilder.Build(
            tree,
            tree,
            "snack_model");
        Assert.NotNull(animated);
        var clip = Assert.Single(animated.SkeletalAnimations);
        var track = Assert.Single(clip.Tracks);
        Assert.Equal(101, track.Times.Count);
        Assert.NotNull(track.Translations);
        Assert.Null(track.Rotations);
        Assert.Equal(1, GltfAnimationChannelCount(animated));
    }

    [CorpusFact]
    public void ScaleOnlyTrackStillCreatesItsNativeMatrixChannel()
    {
        var tree = LoadTree(
            AweGame.ScoobyDoo2,
            "Models/Items/Panel/chipblack_model.GR2");
        var sourceClip = Assert.Single(Gr2AnimationReader.Read(tree));
        var sourceGroup = Assert.Single(sourceClip.TrackGroups);
        var sourceTrack = Assert.Single(sourceGroup.TransformTracks, static track =>
            track.PositionCurve.IsEmpty &&
            track.OrientationCurve.IsEmpty &&
            !track.ScaleShearCurve.IsEmpty);
        Assert.Equal(0, sourceTrack.ScaleShearCurve.Degree);
        Assert.Equal(1, sourceTrack.ScaleShearCurve.KnotCount);

        var document = Gr2ModelBuilder.Build(tree, tree, "chipblack_model");
        Assert.NotNull(document);
        var clip = Assert.Single(document.SkeletalAnimations);
        var matrixTrack = Assert.Single(clip.MatrixTracks);

        Assert.Equal(ModelKeyframeInterpolation.StepNext, matrixTrack.Interpolation);
        Assert.Single(matrixTrack.Times);
        Assert.Single(matrixTrack.Matrices);
        Assert.EndsWith("_scaleShear", document.Nodes[matrixTrack.NodeIndex].Name);
    }

    [CorpusFact]
    public void BiologistAnimationMapsSparseTracksByExactBoneNameAndExportsEveryChannel()
    {
        var modelTree = LoadTree(
            AweGame.LightsCameraPants,
            "Models/biologist/biologist_model.GR2");
        var animationTree = LoadTree(
            AweGame.LightsCameraPants,
            "Models/biologist/biologist_idle1.GR2");

        var sourceClip = Assert.Single(Gr2AnimationReader.Read(animationTree));
        var sourceGroup = Assert.Single(sourceClip.TrackGroups);
        Assert.Equal("Bone_00", sourceGroup.Name);
        Assert.Equal(28, sourceGroup.TransformTracks.Count);
        Assert.Contains(sourceGroup.TransformTracks, static track => track.Name == "Bone_28");
        Assert.DoesNotContain(sourceGroup.TransformTracks, static track => track.Name == "Bone28");

        var document = Gr2ModelBuilder.Build(
            modelTree,
            animationTree,
            "biologist_model");
        Assert.NotNull(document);
        Assert.Equal(33, Assert.Single(document.Skins).JointNodeIndices.Length);

        var clip = Assert.Single(document.SkeletalAnimations);
        var translations = clip.Tracks.Where(static track => track.Translations is not null).ToArray();
        var rotations = clip.Tracks.Where(static track => track.Rotations is not null).ToArray();
        Assert.Equal(27, translations.Length);
        Assert.Equal(27, rotations.Length);
        Assert.Equal(28, clip.Tracks.Count);
        Assert.All(clip.Tracks, static track => Assert.Equal(121, track.Times.Count));
        Assert.All(translations, static track => Assert.Equal(121, track.Translations!.Count));
        Assert.All(rotations, static track => Assert.Equal(121, track.Rotations!.Count));

        var indexedNodes = document.Nodes.Select((node, index) => (node, index));
        var exactNode = Assert.Single(indexedNodes,
            static item => item.node.Name == "Bone_28");
        var nearNode = Assert.Single(indexedNodes,
            static item => item.node.Name == "Bone28");
        Assert.Contains(clip.Tracks, track => track.NodeIndex == exactNode.index);
        Assert.DoesNotContain(clip.Tracks, track => track.NodeIndex == nearNode.index);

        var bone01 = Assert.Single(indexedNodes,
            static item => item.node.Name == "Bone_01");
        var bone01Track = Assert.Single(clip.Tracks,
            track => track.NodeIndex == bone01.index);
        Assert.Null(bone01Track.Translations);
        Assert.NotNull(bone01Track.Rotations);

        var bone11 = Assert.Single(indexedNodes,
            static item => item.node.Name == "Bone_11");
        var bone11Track = Assert.Single(clip.Tracks,
            track => track.NodeIndex == bone11.index);
        Assert.NotNull(bone11Track.Translations);
        Assert.Null(bone11Track.Rotations);

        foreach (var track in rotations)
        {
            var values = track.Rotations!;
            for (var index = 0; index < values.Count; index++)
            {
                var value = values[index];
                Assert.True(IsFinite(value),
                    $"Node {track.NodeIndex} sample {index} is non-finite: {value}.");
                Assert.InRange(value.LengthSquared(), 0.9999f, 1.0001f);
                if (index > 0)
                {
                    Assert.True(Quaternion.Dot(values[index - 1], value) >= 0,
                        $"Node {track.NodeIndex} changes quaternion hemisphere at sample {index}.");
                }
            }
        }

        Assert.Equal(54, GltfAnimationChannelCount(document));

        var sourceRoot = Assert.Single(sourceGroup.TransformTracks,
            static track => track.Name == "Bone_00");
        Span<float> sourceTranslation = stackalloc float[3];
        Span<float> sourceRotation = stackalloc float[4];
        Assert.True(sourceRoot.PositionCurve.TryEvaluate(
            0, sourceTranslation, duration: sourceClip.Duration));
        Assert.True(sourceRoot.OrientationCurve.TryEvaluate(
            0, sourceRotation, duration: sourceClip.Duration));
        var rawRoot = Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(new Quaternion(
                          sourceRotation[0], sourceRotation[1], sourceRotation[2], sourceRotation[3]))) *
                      Matrix4x4.CreateTranslation(new Vector3(
                          sourceTranslation[0], sourceTranslation[1], sourceTranslation[2]));

        var emittedRoot = Assert.Single(clip.Tracks,
            track => track.NodeIndex == Assert.Single(indexedNodes,
                static item => item.node.Name == "Bone_00").index);
        var emittedLocal = Matrix4x4.CreateFromQuaternion(emittedRoot.Rotations![0]) *
                           Matrix4x4.CreateTranslation(emittedRoot.Translations![0]);
        var parentNode = Assert.Single(document.Nodes,
            node => node.ChildNodeIndices.Contains(emittedRoot.NodeIndex));
        AssertMatrixNear(
            rawRoot * sourceGroup.InitialPlacement,
            emittedLocal * parentNode.Transform,
            2e-3f);

        var deformation = SkinnedAnimationAssert.MeasureScaleAware(document);
        Assert.Equal(6_110, deformation.Edges);
        Assert.True(float.IsFinite(deformation.WorstFrameP99OverBindP99));
        Assert.True(float.IsFinite(deformation.MaximumOverLongestBind));
        Assert.InRange(deformation.WorstFrameP99OverBindP99, 0.1f, 1f);
        Assert.InRange(deformation.MaximumOverLongestBind, 0.1f, 1f);
    }

    [CorpusFact]
    public void BiologistIdlet1PreservesNativeVaryingShearAsMatrixKeys()
    {
        var modelTree = LoadTree(
            AweGame.LightsCameraPants,
            "Models/biologist/biologist_model.GR2");
        var animationTree = LoadTree(
            AweGame.LightsCameraPants,
            "Models/biologist/biologist_idlet1.GR2");
        var sourceClip = Assert.Single(Gr2AnimationReader.Read(animationTree));
        var sourceGroup = Assert.Single(sourceClip.TrackGroups);
        var sourceBone13 = Assert.Single(sourceGroup.TransformTracks,
            static track => track.Name == "Bone_13");
        Assert.Equal(1, sourceBone13.ScaleShearCurve.Degree);
        Assert.Equal(175, sourceBone13.ScaleShearCurve.KnotCount);
        Assert.Equal(175 * 9, sourceBone13.ScaleShearCurve.Controls.Length);

        var document = Gr2ModelBuilder.Build(
            modelTree,
            animationTree,
            "biologist_model");
        Assert.NotNull(document);
        var clip = Assert.Single(document.SkeletalAnimations);
        var indexedNodes = document.Nodes.Select((node, index) => (node, index));
        var bone13 = Assert.Single(indexedNodes,
            static item => item.node.Name == "Bone_13");
        var bone13MatrixNode = Assert.Single(
            bone13.node.ChildNodeIndices.Select(index => (node: document.Nodes[index], index)),
            static item => item.node.Name == "Bone_13_scaleShear");
        var bone13MatrixTrack = Assert.Single(clip.MatrixTracks,
            track => track.NodeIndex == bone13MatrixNode.index);

        Assert.Null(bone13MatrixNode.node.LocalTrs);
        Assert.Equal(ModelKeyframeInterpolation.Linear, bone13MatrixTrack.Interpolation);
        Assert.Equal(175, bone13MatrixTrack.Times.Count);
        Assert.Equal(175, bone13MatrixTrack.Matrices.Count);
        Assert.Equal(sourceBone13.ScaleShearCurve.Knots.ToArray(), bone13MatrixTrack.Times);
        Assert.Contains(
            bone13MatrixTrack.Matrices.Skip(1),
            matrix => IsVaryingShear(bone13MatrixTrack.Matrices[0], matrix));
        var sourceScaleShear = sourceBone13.ScaleShearCurve.Controls;
        for (var key = 0; key < bone13MatrixTrack.Matrices.Count; key++)
        {
            var control = sourceScaleShear.Slice(key * 9, 9);
            AssertMatrixNear(
                new Matrix4x4(
                    control[0], control[1], control[2], 0,
                    control[3], control[4], control[5], 0,
                    control[6], control[7], control[8], 0,
                    0, 0, 0, 1),
                bone13MatrixTrack.Matrices[key],
                0);
        }

        Assert.Equal(
            clip.Tracks.Sum(static track =>
                (track.Translations is null ? 0 : 1) +
                (track.Rotations is null ? 0 : 1) +
                (track.Scales is null ? 0 : 1)),
            GltfAnimationChannelCount(document));

        var deformation = SkinnedAnimationAssert.MeasureScaleAware(document);
        Assert.Equal(6_110, deformation.Edges);
        Assert.True(float.IsFinite(deformation.WorstFrameP99OverBindP99));
        Assert.True(float.IsFinite(deformation.MaximumOverLongestBind));
        Assert.InRange(deformation.WorstFrameP99OverBindP99, 1.4f, 1.6f);
        Assert.InRange(deformation.MaximumOverLongestBind, 1.2f, 1.4f);
    }

    [CorpusFact]
    public void NonRootMatrixOnlyTrackDoesNotAllocateTheDenseTrsSampleGrid()
    {
        var modelTree = LoadTree(
            AweGame.LightsCameraPants,
            "Models/biologist/biologist_model.GR2");
        var animationTree = LoadTree(
            AweGame.LightsCameraPants,
            "Models/biologist/biologist_idlet1.GR2");
        var sourceClip = Assert.Single(Gr2AnimationReader.Read(animationTree));
        var sourceGroup = Assert.Single(sourceClip.TrackGroups);
        var sourceBone13 = Assert.Single(sourceGroup.TransformTracks,
            static track => track.Name == "Bone_13");
        var emptyPosition = sourceGroup.TransformTracks
            .Select(static track => track.PositionCurve)
            .First(static curve => curve.IsEmpty);
        var emptyOrientation = sourceGroup.TransformTracks
            .Select(static track => track.OrientationCurve)
            .First(static curve => curve.IsEmpty);
        var scaleOnlyTrack = new Gr2TransformTrack(
            sourceBone13.Name,
            emptyPosition,
            emptyOrientation,
            sourceBone13.ScaleShearCurve);
        var scaleOnlyGroup = sourceGroup with { TransformTracks = [scaleOnlyTrack] };
        var tinyStepClip = sourceClip with
        {
            TimeStep = 1e-9f,
            TrackGroups = [scaleOnlyGroup]
        };

        var document = Gr2ModelBuilder.Build(modelTree, [tinyStepClip], "biologist_model");

        Assert.NotNull(document);
        var output = Assert.Single(document.SkeletalAnimations);
        Assert.Empty(output.Tracks);
        Assert.Single(output.MatrixTracks);
    }

    [CorpusFact]
    public void AnimationOnlyFileDoesNotInventAModelDocument()
    {
        var animationTree = LoadTree(
            AweGame.LightsCameraPants,
            "Models/biologist/biologist_idle1.GR2");

        Assert.Null(Gr2ModelBuilder.Build(
            animationTree,
            animationTree,
            "biologist_idle1"));
    }

    private Gr2TypeTree LoadTree(AweGame game, string relativePath)
    {
        var build = paths.Build(game);
        Assert.SkipUnless(build is not null, $"{game} is not staged.");
        var path = build.File(relativePath);
        Assert.SkipUnless(path is not null, $"{relativePath} is not staged.");
        return Gr2TypeTree.Parse(Gr2Container.Parse(
            File.ReadAllBytes(path), Path.GetFileName(path)));
    }

    private static int GltfAnimationChannelCount(LegacyModelDocument document)
    {
        var (glb, _) = GltfModelExporter.BuildGlbBytes(document);
        Assert.NotNull(glb);
        Assert.True(glb.Length > 20);
        Assert.Equal(0x46546c67u, BitConverter.ToUInt32(glb, 0));
        var jsonLength = BitConverter.ToInt32(glb, 12);
        Assert.Equal(0x4e4f534au, BitConverter.ToUInt32(glb, 16));
        using var json = JsonDocument.Parse(glb.AsMemory(20, jsonLength));
        return json.RootElement.TryGetProperty("animations", out var animations)
            ? animations.EnumerateArray().Sum(static animation =>
                animation.GetProperty("channels").GetArrayLength())
            : 0;
    }

    private static bool IsFinite(Quaternion value)
    {
        return float.IsFinite(value.X) &&
               float.IsFinite(value.Y) &&
               float.IsFinite(value.Z) &&
               float.IsFinite(value.W);
    }

    private static bool IsVaryingShear(Matrix4x4 first, Matrix4x4 value)
    {
        var hasShear = MathF.Max(
            MathF.Max(MathF.Abs(value.M12), MathF.Abs(value.M13)),
            MathF.Max(
                MathF.Max(MathF.Abs(value.M21), MathF.Abs(value.M23)),
                MathF.Max(MathF.Abs(value.M31), MathF.Abs(value.M32)))) > 1e-6f;
        if (!hasShear)
        {
            return false;
        }

        ReadOnlySpan<float> left =
        [
            first.M11, first.M12, first.M13,
            first.M21, first.M22, first.M23,
            first.M31, first.M32, first.M33
        ];
        ReadOnlySpan<float> right =
        [
            value.M11, value.M12, value.M13,
            value.M21, value.M22, value.M23,
            value.M31, value.M32, value.M33
        ];
        for (var index = 0; index < left.Length; index++)
        {
            if (MathF.Abs(left[index] - right[index]) > 1e-6f)
            {
                return true;
            }
        }

        return false;
    }

    private static void AssertMatrixNear(Matrix4x4 expected, Matrix4x4 actual, float tolerance)
    {
        ReadOnlySpan<float> left =
        [
            expected.M11, expected.M12, expected.M13, expected.M14,
            expected.M21, expected.M22, expected.M23, expected.M24,
            expected.M31, expected.M32, expected.M33, expected.M34,
            expected.M41, expected.M42, expected.M43, expected.M44
        ];
        ReadOnlySpan<float> right =
        [
            actual.M11, actual.M12, actual.M13, actual.M14,
            actual.M21, actual.M22, actual.M23, actual.M24,
            actual.M31, actual.M32, actual.M33, actual.M34,
            actual.M41, actual.M42, actual.M43, actual.M44
        ];
        for (var index = 0; index < left.Length; index++)
        {
            Assert.InRange(MathF.Abs(left[index] - right[index]), 0, tolerance);
        }
    }
}