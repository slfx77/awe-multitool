using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks authored JN2 idle thumbnails against the same source's explicitly requested native animation.</summary>
public sealed class GrannyIdleThumbnailTests(TestPaths paths)
{
    /// <summary>Each verified source keeps its own appearance and animation, leaving ordinary inspector preparation unchanged.</summary>
    [CorpusFact]
    public void VerifiedIdleThumbnailsUseTheExactSelfContainedAnimation()
    {
        var build = paths.Build(AweGame.JimmyVsNegatron);
        Assert.SkipUnless(build is not null, "The existing JN2 corpus is unavailable.");
        foreach (var name in new[] { "jimmyidle.grn", "cindyidle.grn" })
        {
            var path = build.File("grn/" + name);
            Assert.SkipUnless(path is not null, "The registered idle source is unavailable.");
            var token = TestContext.Current.CancellationToken;
            var request = new ModelPreviewRequest(ModelSource.Granny1, path, name);
            var thumbnail = ModelPreviewBuilder.PrepareThumbnail(request, build.InstalledDir, token);
            Assert.NotNull(thumbnail.IdleBinding);
            Assert.Equal(name, thumbnail.IdleBinding.Registration.File, StringComparer.OrdinalIgnoreCase);
            Assert.Equal("IDLE", thumbnail.IdleBinding.Registration.Tag);
            Assert.Equal(0, thumbnail.CaptureClipIndex);
            Assert.NotNull(thumbnail.ContentHash);
            Assert.True(NativeModelPreviewAdmission.TryAdapt(thumbnail.Model.Document!, out var actual, out var reason, token), reason);
            Assert.Single(actual.Animations);
            Assert.Empty(ModelPreviewBuilder.Prepare(request, cancellationToken: token).Document!.SkeletalAnimations);

            var explicitClip = ModelPreviewBuilder.Prepare(request with { AnimateOwnAnimation = true }, cancellationToken: token);
            Assert.True(NativeModelPreviewAdmission.TryAdapt(explicitClip.Document!, out var expected, out reason, token), reason);
            Assert.Equal(expected.Nodes.Count, actual.Nodes.Count);
            Assert.Equal(expected.Meshes.Count, actual.Meshes.Count);
            Assert.Equal(expected.Images.Count, actual.Images.Count);
            for (var index = 0; index < expected.Images.Count; index++)
                Assert.Equal(expected.Images[index].CopyContent(), actual.Images[index].CopyContent());

            var actualEvaluator = new ScenePoseEvaluator(actual, token);
            var expectedEvaluator = new ScenePoseEvaluator(expected, token);
            var actualPose = actualEvaluator.CreateWorkspace(0, cancellationToken: token);
            var expectedPose = expectedEvaluator.CreateWorkspace(0, cancellationToken: token);
            actualEvaluator.EvaluateClip(actualPose, thumbnail.CaptureClipIndex.Value, 0, token);
            expectedEvaluator.EvaluateClip(expectedPose, 0, 0, token);
            Assert.Equal(expectedPose.Instances.Count, actualPose.Instances.Count);
            for (var index = 0; index < actualPose.Instances.Count; index++)
                Assert.Equal(expectedPose.GetWorldPositions(index).ToArray(), actualPose.GetWorldPositions(index).ToArray());
        }
    }
}
