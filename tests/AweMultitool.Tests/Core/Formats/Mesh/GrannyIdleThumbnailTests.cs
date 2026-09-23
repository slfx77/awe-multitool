using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks registered idle binding without substituting animation-only sources for model-bearing files.</summary>
public sealed class GrannyIdleThumbnailTests(TestPaths paths)
{
    /// <summary>Verified class registrations supply an idle while preserving the selected base model and its source-read identity.</summary>
    [CorpusFact]
    public void RegisteredIdleSourcesDoNotImplySelfContainedCharacterModels()
    {
        var build = paths.Build(AweGame.JimmyVsNegatron);
        Assert.SkipUnless(build is not null, "The existing JN2 corpus is unavailable.");
        var token = TestContext.Current.CancellationToken;
        foreach (var actor in new[] { "jimmy", "cindy" })
        {
            var idlePath = build.File("grn/" + actor + "idle.grn");
            var basePath = build.File("grn/" + actor + "base.grn");
            Assert.SkipUnless(idlePath is not null && basePath is not null, "The registered body/idle source pair is unavailable.");
            var binding = GamClassTable.FindVerifiedIdle(idlePath, cancellationToken: token);
            Assert.NotNull(binding);
            Assert.Equal("IDLE", binding.Registration.Tag);
            var source = GrannyFile.Parse(File.ReadAllBytes(idlePath), idlePath);
            var body = Assert.IsType<GrannySection>(source.Body);
            var map = GrnSkeletonIdentityMap.Read(body, body.OfCode(0x0506).Count());
            Assert.NotNull(map);
            Assert.Contains("Bip01 Head", map.BoneNames);
            var clip = Assert.IsType<GrnClip>(GrnAnimation.Decode(source, actor));
            var indices = map.MatchTracks(clip);
            Assert.Equal(map.BoneObjectIds, indices.Select(index => clip.Tracks[index].ObjectId));

            var idle = ModelPreviewBuilder.PrepareThumbnail(
                new ModelPreviewRequest(ModelSource.Granny1, idlePath, actor), build.InstalledDir, token);
            Assert.False(idle.Model.HasContent);
            var request = new ModelPreviewRequest(ModelSource.Granny1, basePath, actor);
            var thumbnail = ModelPreviewBuilder.PrepareThumbnail(request, build.InstalledDir, token);
            Assert.True(thumbnail.Model.HasContent);
            Assert.Equal(Path.GetFullPath(basePath), thumbnail.Model.Document!.SourceIdentity);
            Assert.Equal(Path.GetFullPath(idlePath), thumbnail.Model.Document.AnimationSourceIdentity);
            Assert.Equal(actor + "idle", Assert.Single(thumbnail.Model.Document.SkeletalAnimations).Name);
            Assert.Equal(binding, thumbnail.IdleBinding);
            Assert.Null(thumbnail.UnavailableIdlePath);
            var explicitThumbnail = ModelPreviewBuilder.PrepareThumbnail(
                request with { AnimationPath = idlePath }, build.InstalledDir, token);
            Assert.Equal(thumbnail.ContentHash, explicitThumbnail.ContentHash);
            var paired = ModelPreviewBuilder.Prepare(
                request with { AnimationPath = idlePath }, cancellationToken: token);
            Assert.True(paired.HasContent);
            Assert.Equal(Path.GetFullPath(idlePath), paired.Document!.AnimationSourceIdentity);
            Assert.Equal(actor + "idle", Assert.Single(paired.Document.SkeletalAnimations).Name);
        }
    }
}
