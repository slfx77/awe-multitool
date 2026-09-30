using System.Numerics;
using System.Text.Json;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Exercises the two authored external idle pairs through model preparation and shared deformation.</summary>
/// <remarks>These gates establish source control preservation and stable playback, not proprietary runtime
/// interpolation parity. The observed degree-two RT curves retain the current interpolation policy.</remarks>
public sealed class GrnExternalAnimationTests(TestPaths paths)
{
    /// <summary>Applying the external source preserves the model's geometry, hierarchy, complete skin and provenance.</summary>
    /// <param name="actor">The exact actor prefix in the verified Jimmy versus Negatron installation.</param>
    [CorpusTheory]
    [InlineData("jimmy")]
    [InlineData("cindy")]
    public void ExternalIdleRetainsModelGeometrySkinAndSourceIdentities(string actor)
    {
        var (modelPath, animationPath) = Pair(actor);
        var rest = Assert.IsType<LegacyModelDocument>(GrannyModelLoader.Load(modelPath));
        var animated = Assert.IsType<LegacyModelDocument>(GrannyModelLoader.Load(modelPath, animationPath: animationPath));
        Assert.Empty(rest.SkeletalAnimations);
        Assert.Equal(Path.GetFullPath(modelPath), animated.SourceIdentity);
        Assert.Equal(Path.GetFullPath(animationPath), animated.AnimationSourceIdentity);
        Assert.Equal(actor + "idle", Assert.Single(animated.SkeletalAnimations).Name);
        Assert.Equal(rest.Name, animated.Name);
        Assert.Equal(rest.TriangleCount, animated.TriangleCount);
        Assert.Equal(rest.Nodes.Count, animated.Nodes.Count);
        for (var index = 0; index < rest.Nodes.Count; index++)
        {
            var before = rest.Nodes[index];
            var after = animated.Nodes[index];
            Assert.Equal(before.Transform, after.Transform);
            Assert.Equal(before.LocalTrs, after.LocalTrs);
            Assert.Equal(before.ChildNodeIndices, after.ChildNodeIndices);
            Assert.Equal(before.MeshIndex, after.MeshIndex);
            Assert.Equal(before.SkinIndex, after.SkinIndex);
        }

        var beforeSkin = Assert.Single(rest.Skins);
        var afterSkin = Assert.Single(animated.Skins);
        Assert.Equal(beforeSkin.SkeletonRootNodeIndex, afterSkin.SkeletonRootNodeIndex);
        Assert.Equal(beforeSkin.JointNodeIndices, afterSkin.JointNodeIndices);
        Assert.Equal(beforeSkin.InverseBindMatrices, afterSkin.InverseBindMatrices);
        Assert.Equal(rest.Meshes.Count, animated.Meshes.Count);
        for (var mesh = 0; mesh < rest.Meshes.Count; mesh++)
        {
            Assert.Equal(rest.Meshes[mesh].Primitives.Count, animated.Meshes[mesh].Primitives.Count);
            for (var primitive = 0; primitive < rest.Meshes[mesh].Primitives.Count; primitive++)
                AssertPrimitiveEqual(rest.Meshes[mesh].Primitives[primitive], animated.Meshes[mesh].Primitives[primitive]);
        }
        Assert.Equal(rest.Textures.Count, animated.Textures.Count);
        for (var texture = 0; texture < rest.Textures.Count; texture++)
            Assert.Equal(rest.Textures[texture].PngBytes, animated.Textures[texture].PngBytes);

        var scene = Normalize(animated);
        Assert.Equal(animated.SourceIdentity, scene.SourceIdentity);
        using var extras = JsonDocument.Parse(Assert.IsType<string>(scene.ExtrasJson));
        Assert.Equal(animated.AnimationSourceIdentity, extras.RootElement.GetProperty("aweAnimationSource").GetString());
    }

    /// <summary>Joins file-local object identities through authored names and checks absolute RT and matrix controls.</summary>
    /// <param name="actor">The exact actor prefix of the known base and idle files.</param>
    [CorpusTheory]
    [InlineData("jimmy")]
    [InlineData("cindy")]
    public void EveryMappedBoneRetainsAbsoluteSourceControls(string actor)
    {
        var (modelPath, animationPath) = Pair(actor);
        var model = GrannyFile.Parse(File.ReadAllBytes(modelPath), Path.GetFileName(modelPath));
        var animation = GrannyFile.Parse(File.ReadAllBytes(animationPath), Path.GetFileName(animationPath));
        var sourceClip = Assert.IsType<GrnClip>(GrnAnimation.Decode(animation, actor + "idle"));
        var document = Assert.IsType<LegacyModelDocument>(GrnModelBuilder.Build(model, animation, actor + "base"));
        var clip = Assert.Single(document.SkeletalAnimations);
        Assert.Equal(sourceClip.Duration, clip.Duration);
        var targetIdentity = Assert.IsType<GrnSkeletonIdentityMap>(
            GrnSkeletonIdentityMap.Read(model.Body!, model.Body!.OfCode(0x0506).Count()));
        var sourceIdentity = Assert.IsType<GrnSkeletonIdentityMap>(
            GrnSkeletonIdentityMap.Read(animation.Body!, animation.Body!.OfCode(0x0506).Count()));
        var sourceById = sourceClip.Tracks.ToDictionary(track => track.ObjectId);
        var sourceByName = sourceIdentity.BoneNames.Select((name, index) =>
            (Name: name, Track: sourceById[sourceIdentity.BoneObjectIds[index]]))
            .ToDictionary(item => item.Name, item => item.Track, StringComparer.Ordinal);
        var missing = 0;
        var differsFromBind = false;
        for (var bone = 0; bone < targetIdentity.BoneNames.Count; bone++)
        {
            var tracks = clip.Tracks.Where(track => track.NodeIndex == bone).ToArray();
            var matrixNode = document.Skins[0].JointNodeIndices[bone];
            if (!sourceByName.TryGetValue(targetIdentity.BoneNames[bone], out var source))
            {
                missing++;
                Assert.Empty(tracks);
                Assert.DoesNotContain(clip.MatrixTracks, track => track.NodeIndex == matrixNode);
                continue;
            }

            var position = Assert.Single(tracks, track => track.Translations is not null);
            var rotation = Assert.Single(tracks, track => track.Rotations is not null);
            Assert.Equal(source.PositionTimes, position.Times);
            Assert.Equal(source.Positions, position.Translations);
            var positionCurve = Assert.IsType<SceneGrannyCurve>(position.TranslationCurve);
            Assert.Equal(source.PositionDegree, (uint)positionCurve.Degree);
            Assert.Equal(source.PositionTimes, positionCurve.Times);
            Assert.Equal(source.Positions.SelectMany(static value => new[] { value.X, value.Y, value.Z }),
                positionCurve.ControlPoints);
            Assert.Equal(source.OrientationTimes, rotation.Times);
            Assert.Equal(source.Orientations.Select(Quaternion.Normalize), rotation.Rotations);
            var matrix = Assert.Single(clip.MatrixTracks, track => track.NodeIndex == matrixNode);
            Assert.Equal(source.ScaleTimes, matrix.Times);
            Assert.Equal(source.ScaleShearMatrices, matrix.Matrices);
            var bind = Assert.IsType<ModelTrs>(document.Nodes[bone].LocalTrs);
            differsFromBind |= Vector3.Distance(bind.Translation, position.Translations![0]) > 0.01f ||
                               MathF.Abs(Quaternion.Dot(bind.Rotation, rotation.Rotations![0])) < 0.999f;
        }
        Assert.Equal(1, missing); // The unweighted model object is absent from each animation-only skeleton.
        Assert.True(differsFromBind, "The authored initial idle pose must not be replaced by the model bind pose.");
    }

    /// <summary>Shared playback changes the bind pose, remains finite, seeks deterministically and avoids broad skin tears.</summary>
    /// <param name="actor">The exact actor prefix of the verified external idle pair.</param>
    [CorpusTheory]
    [InlineData("jimmy")]
    [InlineData("cindy")]
    public void SharedPlaybackIsFiniteRepeatableAndDoesNotTearBroadly(string actor)
    {
        var (modelPath, animationPath) = Pair(actor);
        var document = Assert.IsType<LegacyModelDocument>(GrannyModelLoader.Load(modelPath, animationPath: animationPath));
        var scene = Normalize(document);
        Assert.All(Assert.Single(scene.Animations).TransformTracks
                .Where(static track => track.Property == SceneTransformProperty.Translation),
            static track => Assert.NotNull(track.GrannyCurve));
        var cancellationToken = TestContext.Current.CancellationToken;
        var evaluator = new ScenePoseEvaluator(scene, cancellationToken);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, 8 * 1024 * 1024, cancellationToken);
        evaluator.EvaluateRest(pose, cancellationToken);
        var rest = Positions(pose);
        evaluator.EvaluateClip(pose, 0, 0, cancellationToken);
        Assert.False(rest.SequenceEqual(Positions(pose)), "Time zero must retain the authored idle pose.");
        var duration = Assert.IsType<float>(Assert.Single(scene.Animations).DurationSeconds);
        evaluator.EvaluateClip(pose, 0, duration * 0.25f, cancellationToken);
        var firstQuarter = Positions(pose);
        foreach (var time in new[] { duration * 0.75f, duration, 0f, duration * 0.5f })
        {
            evaluator.EvaluateClip(pose, 0, time, cancellationToken);
            Assert.NotEmpty(Positions(pose));
        }
        evaluator.EvaluateClip(pose, 0, duration * 0.25f, cancellationToken);
        Assert.Equal(firstQuarter, Positions(pose));

        var stretch = SkinnedAnimationAssert.Measure(document);
        Assert.True(stretch.WorstFrameP99 < 3f,
            $"{actor} idle tears broadly: p99={stretch.WorstFrameP99:F3}x, max={stretch.Maximum:F3}x, " +
            $"{stretch.WorstFrameOverThree}/{stretch.Edges} edges >3x.");
        Assert.True(stretch.Maximum < 12f, $"{actor} idle has an implausible spike: max={stretch.Maximum:F3}x.");
    }

    /// <summary>Resolves only the named installed fixture pair and skips explicitly when that corpus is unavailable.</summary>
    /// <param name="actor">The known actor prefix.</param>
    /// <returns>The exact base and separately authored idle source paths.</returns>
    private (string Model, string Animation) Pair(string actor)
    {
        var build = paths.Build(AweGame.JimmyVsNegatron);
        Assert.SkipUnless(build is not null, "Jimmy versus Negatron is not staged.");
        var model = build!.File($"grn/{actor}base.grn");
        var animation = build.File($"grn/{actor}idle.grn");
        Assert.SkipUnless(model is not null && animation is not null, $"The {actor} base/idle fixtures are not staged.");
        return (model!, animation!);
    }

    /// <summary>Checks topology, vertex attributes and complete skin influences without relying on collection identity.</summary>
    /// <param name="before">The model built at rest.</param><param name="after">The model with an external clip.</param>
    private static void AssertPrimitiveEqual(ModelPrimitive before, ModelPrimitive after)
    {
        Assert.Equal(before.MaterialIndex, after.MaterialIndex);
        Assert.Equal(before.Vertices, after.Vertices);
        Assert.Equal(before.Indices, after.Indices);
        Assert.NotNull(before.VertexSkin);
        Assert.NotNull(after.VertexSkin);
        Assert.Equal(before.VertexSkin.Count, after.VertexSkin.Count);
        for (var vertex = 0; vertex < before.VertexSkin.Count; vertex++)
        {
            Assert.Equal(before.VertexSkin[vertex].Joints, after.VertexSkin[vertex].Joints);
            Assert.Equal(before.VertexSkin[vertex].Weights, after.VertexSkin[vertex].Weights);
            Assert.Equal(before.VertexSkin[vertex].AllInfluences, after.VertexSkin[vertex].AllInfluences);
        }
    }

    /// <summary>Adopts the actual prepared document through the same portable native admission used by the application.</summary>
    /// <param name="document">The prepared actor and selected external animation.</param>
    /// <returns>The normalized shared scene, including its original provenance.</returns>
    private static ModelDocument Normalize(LegacyModelDocument document)
    {
        Assert.True(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        return scene;
    }

    /// <summary>Copies current world positions and rejects nonfinite deformation before the next evaluation mutates buffers.</summary>
    /// <param name="pose">The coherent shared playback workspace.</param>
    /// <returns>Owned positions in stable placement and vertex order.</returns>
    private static Vector3[] Positions(ScenePoseWorkspace pose)
    {
        var result = Enumerable.Range(0, pose.Instances.Count)
            .SelectMany(index => pose.GetWorldPositions(index).ToArray()).ToArray();
        Assert.NotEmpty(result);
        Assert.All(result, position => Assert.True(
            float.IsFinite(position.X) && float.IsFinite(position.Y) && float.IsFinite(position.Z)));
        return result;
    }
}
