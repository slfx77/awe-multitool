using System.Numerics;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Scene;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks the measured LCP default idle through production preparation and actual local source replacement.</summary>
public sealed class Gr2IdleThumbnailTests(TestPaths paths) : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("awt-gr2-idle-").FullName;

    /// <summary>Releases only this test's verified immediate child of the system temporary directory.</summary>
    public void Dispose()
    {
        var target = Path.GetFullPath(_root);
        Assert.Equal(Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())), Path.GetDirectoryName(target),
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        Assert.StartsWith("awt-gr2-idle-", Path.GetFileName(target), StringComparison.Ordinal);
        Directory.Delete(target, true);
        GC.SuppressFinalize(this);
    }

    /// <summary>The registered NPC defaults to the same complete animated geometry as explicit selection and keeps source edits out of cache hits.</summary>
    /// <param name="relativeModel">The measured installation-relative model identity.</param>
    /// <param name="idleFile">The engine-selected sibling clip filename.</param>
    /// <param name="relativeScene">The authored NPC scene supplying default-idle evidence.</param>
    /// <param name="profile">The expected measured provenance identity.</param>
    /// <param name="displayName">The existing workflow's model label.</param>
    [CorpusTheory]
    [InlineData("Models/biologist/biologist_model.GR2", "biologist_idle1.GR2",
        "scenes/L3D_jellyfields/JF_prof.sb5", Gr2ModelIdleBinding.Profile, "Biologist")]
    [InlineData("Models/NewsReporter/reporter_model.GR2", "reporter_idle1.GR2",
        "scenes/L3C_jellyCon/JC_report.sb5", "lcp-newsreporter-default-idle1-v1", "Reporter")]
    public async Task VerifiedNpcUsesItsIdleAndRetiresChangedEvidence(string relativeModel, string idleFile,
        string relativeScene, string profile, string displayName)
    {
        var token = TestContext.Current.CancellationToken;
        var build = paths.Build(AweGame.LightsCameraPants);
        Assert.SkipUnless(build is not null, "The measured LCP installation is not staged.");
        var relativeClip = relativeModel[..(relativeModel.LastIndexOf('/') + 1)] + idleFile;
        foreach (var relative in new[] { "sb_lcp.exe", relativeModel, relativeClip, relativeScene })
        {
            var original = build.File(relative);
            Assert.SkipUnless(original is not null, "The measured NPC model, idle or revision evidence is unavailable.");
            var destination = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            await using var input = File.OpenRead(original);
            await using var output = File.Create(destination);
            await input.CopyToAsync(output, token);
        }
        var model = Path.Combine(_root, relativeModel.Replace('/', Path.DirectorySeparatorChar));
        var clip = Path.Combine(Path.GetDirectoryName(model)!, idleFile);
        var request = new ModelPreviewRequest(ModelSource.Granny2, model, displayName);
        var automatic = ModelPreviewBuilder.PrepareThumbnail(request, _root, token);
        var binding = Assert.IsType<ModelIdleBinding>(automatic.IdleBinding);
        Assert.Equal(clip, binding.AnimationPath);
        Assert.Equal(profile, binding.OwnerIdentity);
        Assert.Equal(Gr2ModelIdleBinding.ExecutableRevision, binding.ExecutableSha256);
        Assert.Null(automatic.UnavailableIdlePath);
        Assert.Equal(0, Assert.IsType<ModelThumbnailAnimation>(automatic.Animation).ClipIndex);
        var automaticScene = Assert.IsType<ModelDocument>(automatic.Model.SharedScene);
        Assert.NotNull(Gr2PortraitBinding.TryCreate(automaticScene, token));
        var bindPose = ModelPreviewBuilder.PrepareThumbnail(request with { ExplicitBindPose = true }, _root, token);
        Assert.Empty(bindPose.Model.SharedScene!.Animations);
        Assert.Null(bindPose.Animation);
        Assert.Null(bindPose.IdleBinding);
        Assert.Null(bindPose.UnavailableIdlePath);
        Assert.NotEqual(automatic.ContentHash, bindPose.ContentHash);
        var explicitPose = ModelPreviewBuilder.PrepareThumbnail(request with { AnimationPath = clip }, _root, token);
        Assert.Null(explicitPose.IdleBinding);
        Assert.Equal(automatic.Animation, explicitPose.Animation);
        Assert.Equal(Positions(explicitPose.Model.SharedScene!, token), Positions(automaticScene, token));
        Assert.Equal(automatic.ContentHash, ModelPreviewBuilder.PrepareThumbnail(request, _root, token).ContentHash);

        // The optional automatic animation may disappear without taking usable base geometry with it.
        var clipBytes = await File.ReadAllBytesAsync(clip, token);
        File.Delete(clip);
        var missing = ModelPreviewBuilder.PrepareThumbnail(request, _root, token);
        Assert.True(missing.Model.HasContent);
        Assert.Null(missing.IdleBinding);
        Assert.Null(missing.Animation);
        Assert.Equal(clip, missing.UnavailableIdlePath);
        Assert.Empty(missing.Model.SharedScene!.Animations);
        Assert.NotEqual(automatic.ContentHash, missing.ContentHash);
        Assert.Throws<FileNotFoundException>(() => ModelPreviewBuilder.PrepareThumbnail(
            request with { AnimationPath = clip }, _root, token));
        await File.WriteAllBytesAsync(clip, clipBytes, token);
        Assert.Equal(automatic.ContentHash, ModelPreviewBuilder.PrepareThumbnail(request, _root, token).ContentHash);

        var corrupt = (byte[])clipBytes.Clone();
        corrupt[0] ^= 0xff;
        await File.WriteAllBytesAsync(clip, corrupt, token);
        var rejected = ModelPreviewBuilder.PrepareThumbnail(request, _root, token);
        Assert.True(rejected.Model.HasContent);
        Assert.Null(rejected.IdleBinding);
        Assert.Equal(clip, rejected.UnavailableIdlePath);
        Assert.NotEqual(automatic.ContentHash, rejected.ContentHash);
        Assert.Throws<InvalidDataException>(() => ModelPreviewBuilder.PrepareThumbnail(
            request with { AnimationPath = clip }, _root, token));
        await File.WriteAllBytesAsync(clip, clipBytes, token);

        // A same-length declaration change with its timestamp restored must invalidate the role and artwork.
        var scenePath = Path.Combine(_root, relativeScene.Replace('/', Path.DirectorySeparatorChar));
        var sceneBytes = await File.ReadAllBytesAsync(scenePath, token);
        using var scene = SceneFile.Parse(sceneBytes, scenePath, token);
        var owner = Assert.Single(scene.Records, record => record.Code == "NPCX" &&
            record.Name.Replace('\\', '/').Equals(relativeModel, StringComparison.OrdinalIgnoreCase));
        var stamp = File.GetLastWriteTimeUtc(scenePath);
        sceneBytes[owner.Offset + 6] = (byte)'X';
        await File.WriteAllBytesAsync(scenePath, sceneBytes, token);
        File.SetLastWriteTimeUtc(scenePath, stamp);
        var changed = ModelPreviewBuilder.PrepareThumbnail(request, _root, token);
        Assert.True(changed.Model.HasContent);
        Assert.Null(changed.IdleBinding);
        Assert.Null(changed.Animation);
        Assert.NotEqual(automatic.ContentHash, changed.ContentHash);
        Assert.Equal(changed.ContentHash, ModelPreviewBuilder.PrepareThumbnail(request, _root, token).ContentHash);
        Assert.NotNull(ModelPreviewBuilder.PrepareThumbnail(request with { AnimationPath = clip }, _root, token).Animation);
    }

    /// <summary>Evaluates every rendered vertex through the shared skinning clock at the actual cached pose time.</summary>
    /// <param name="scene">The complete normalized selected model and animation.</param>
    /// <param name="cancellationToken">Cancels pose allocation and evaluation.</param>
    /// <returns>All placed world vertices in stable instance order.</returns>
    private static Vector3[] Positions(ModelDocument scene, CancellationToken cancellationToken)
    {
        var evaluator = new ScenePoseEvaluator(scene, cancellationToken);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, cancellationToken);
        evaluator.EvaluateClip(pose, 0, 0, cancellationToken);
        return Enumerable.Range(0, pose.Instances.Count).SelectMany(index => pose.GetWorldPositions(index).ToArray()).ToArray();
    }
}
