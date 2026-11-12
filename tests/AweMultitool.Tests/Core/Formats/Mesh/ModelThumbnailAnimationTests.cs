using System.Globalization;
using System.Numerics;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Localization;
using AweMultitool.Tests.Core.Formats.Granny;
using Slfx77.Multitool.Core.Localization;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks the gallery's explicit animation choice through original GR2 files and the production thumbnail preparation.</summary>
public sealed class ModelThumbnailAnimationTests : IDisposable
{
    private static readonly string[] AuthoredClipNames = ["capture-x", "capture-y"];
    private readonly string _root = Directory.CreateTempSubdirectory("awt-thumbnail-pose-").FullName;

    /// <summary>Removes only this fixture's verified immediate child of the system temporary directory.</summary>
    public void Dispose()
    {
        var target = Path.GetFullPath(_root);
        Assert.Equal(Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())), Path.GetDirectoryName(target),
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        Assert.StartsWith("awt-thumbnail-pose-", Path.GetFileName(target), StringComparison.Ordinal);
        Directory.Delete(target, true);
        GC.SuppressFinalize(this);
    }

    /// <summary>An explicitly selected unregistered GR2 clip retains its authored initial pose instead of becoming rest artwork.</summary>
    [Fact]
    public async Task ExplicitGr2AnimationSelectsItsInitialPoseWithoutClaimingRegisteredIdle()
    {
        var request = await WriteSources(Gr2RootPlacementFixture.Create(Matrix4x4.CreateTranslation(7, 3, 0)));
        var prepared = Prepare(request);
        var scene = Assert.IsType<ModelDocument>(prepared.Model.SharedScene);
        var selected = Assert.IsType<ModelThumbnailAnimation>(prepared.Animation);

        Assert.Null(prepared.IdleBinding);
        Assert.Null(prepared.UnavailableIdlePath);
        Assert.Equal(0, selected.ClipIndex);
        Assert.Equal(1, selected.ClipCount);
        Assert.Equal(Assert.Single(scene.Animations).Name, selected.Name);
        Assert.Equal(Path.GetFullPath(request.Path), scene.SourceIdentity);
        Assert.False(Positions(scene, selected.ClipIndex).SequenceEqual(Positions(scene, null)),
            "The explicit clip's authored initial placement must not become the model rest pose.");
        Assert.Null(GrnPortraitBinding.TryCreate(scene));

        var message = Assert.Single(prepared.PoseMessages());
        var ordinary = message.Resolve(AppStrings.Create(CultureInfo.GetCultureInfo("en-US")));
        Assert.Contains(selected.Name, ordinary, StringComparison.Ordinal);
        Assert.Contains("clip 1 of 1", ordinary, StringComparison.Ordinal);
        Assert.Contains("0 seconds", ordinary, StringComparison.Ordinal);
        Assert.DoesNotContain("Registered idle", ordinary, StringComparison.Ordinal);
        var pseudo = message.Resolve(AppStrings.Create(CultureInfo.GetCultureInfo("en-US"), true));
        Assert.NotEqual(ordinary, pseudo);
        Assert.Contains(selected.Name, pseudo, StringComparison.Ordinal);
    }

    /// <summary>A selected multi-clip file follows the native first-clip default while retaining and reporting every authored clip.</summary>
    [Fact]
    public async Task MultipleClipsMatchTheNativePreviewDefaultAndAreNotSilentlyIgnored()
    {
        var request = await WriteSources(Gr2MultiClipFixture.Create());
        var prepared = Prepare(request);
        var scene = Assert.IsType<ModelDocument>(prepared.Model.SharedScene);
        var selected = Assert.IsType<ModelThumbnailAnimation>(prepared.Animation);

        Assert.Equal(AuthoredClipNames, scene.Animations.Select(clip => clip.Name));
        Assert.Equal(0, selected.ClipIndex);
        Assert.Equal("capture-x", selected.Name);
        Assert.Equal(2, selected.ClipCount);
        Assert.Null(prepared.IdleBinding);
        var message = Assert.Single(prepared.PoseMessages()).Resolve(AppStrings.Create(CultureInfo.GetCultureInfo("en-US")));
        Assert.Contains("capture-x", message, StringComparison.Ordinal);
        Assert.Contains("clip 1 of 2", message, StringComparison.Ordinal);
        Assert.Contains("0 seconds", message, StringComparison.Ordinal);
        Assert.DoesNotContain("Registered idle", message, StringComparison.Ordinal);
        var preview = ModelPreviewBuilder.Prepare(request, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(Positions(preview.SharedScene!, 0), Positions(scene, selected.ClipIndex));
    }

    /// <summary>Both shared fallbacks and application pose messages use their actual owner under pseudo-localization.</summary>
    [Fact]
    public void PseudoLocalizedThumbnailCatalogRetainsBothMessageOwners()
    {
        var culture = CultureInfo.GetCultureInfo("en-US");
        var application = AppStrings.Create(culture, true);
        var shared = SharedStrings.Create(culture, true);
        var catalog = new ModelThumbnailStringCatalog(application, shared);
        Assert.Equal(shared.GetString("Models.Thumbnail.RestPose"), catalog.GetString("Models.Thumbnail.RestPose"));
        Assert.Equal(shared.GetString("Models.Thumbnail.FullModelFraming"), catalog.GetString("Models.Thumbnail.FullModelFraming"));
        Assert.Equal(application.GetString("Models.Thumbnail.SelectedPose"), catalog.GetString("Models.Thumbnail.SelectedPose"));
        Assert.Equal(application.GetString("Models.Thumbnail.EngineDefaultIdle"), catalog.GetString("Models.Thumbnail.EngineDefaultIdle"));
        Assert.Equal(application.GetString("Models.Thumbnail.ShapeSummary"), catalog.GetString("Models.Thumbnail.ShapeSummary"));
        Assert.Equal(application.GetString("Models.Thumbnail.AnimationSummary"), catalog.GetString("Models.Thumbnail.AnimationSummary"));
        Assert.Equal(application.GetString("Models.Thumbnail.OwnAnimationSummary"), catalog.GetString("Models.Thumbnail.OwnAnimationSummary"));
        Assert.Equal(application.GetString("Models.Thumbnail.DirectoryOrdinal"), catalog.GetString("Models.Thumbnail.DirectoryOrdinal"));
        Assert.DoesNotContain("Models.Thumbnail", catalog.GetString("Models.Thumbnail.DirectoryOrdinal"), StringComparison.Ordinal);
        var selected = catalog.Format("Models.Thumbnail.SelectedPose", "capture-x", 1, 2);
        Assert.Equal(application.Format("Models.Thumbnail.SelectedPose", "capture-x", 1, 2), selected);
        Assert.Contains("capture-x", selected, StringComparison.Ordinal);
        Assert.DoesNotContain("Models.Thumbnail", selected, StringComparison.Ordinal);
        Assert.DoesNotContain("Models.Thumbnail", catalog.GetString("Models.Thumbnail.RestPose"), StringComparison.Ordinal);
        Assert.Equal(application.GetString("Models.Thumbnail.CharacterFraming"), catalog.GetString("Models.Thumbnail.CharacterFraming"));
        Assert.DoesNotContain("Models.Thumbnail", catalog.GetString("Models.Thumbnail.CharacterFraming"), StringComparison.Ordinal);
        Assert.Equal(application.GetString("Models.Thumbnail.HeadFraming"), catalog.GetString("Models.Thumbnail.HeadFraming"));
        Assert.DoesNotContain("Models.Thumbnail", catalog.GetString("Models.Thumbnail.HeadFraming"), StringComparison.Ordinal);
    }

    /// <summary>Clearing a selected animation returns rest; same-length initial-pose edits change both pixels' inputs and source identity.</summary>
    [Fact]
    public async Task ExplicitPoseEditsInvalidateTheFingerprintAndClearingReturnsRest()
    {
        var animation = Gr2RootPlacementFixture.Create(Matrix4x4.CreateTranslation(7, 3, 0));
        var request = await WriteSources(animation);
        var first = Prepare(request);
        var still = Prepare(request with { AnimationPath = null });
        Assert.Null(still.Animation);
        Assert.Empty(still.Model.SharedScene!.Animations);
        Assert.NotEqual(first.ContentHash, still.ContentHash);
        Assert.Contains("rest pose", Assert.Single(still.PoseMessages()).Resolve(SharedStrings.Create()), StringComparison.Ordinal);

        var path = request.AnimationPath!;
        var timestamp = File.GetLastWriteTimeUtc(path);
        var length = new FileInfo(path).Length;
        // The fixture stores its first position control at section offset 1456. Change that
        // sampled X value; independent group placement does not alter the native local pose.
        var initialPositionOffset = Assert.Single(Gr2Container.Parse(animation, path).Sections).DataOffset + 1456;
        Assert.Equal(0f, System.Buffers.Binary.BinaryPrimitives.ReadSingleLittleEndian(animation.AsSpan(initialPositionOffset)));
        System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(animation.AsSpan(initialPositionOffset), 17f);
        await File.WriteAllBytesAsync(path, animation, TestContext.Current.CancellationToken);
        File.SetLastWriteTimeUtc(path, timestamp);
        var changed = Prepare(request);
        Assert.Equal(length, new FileInfo(path).Length);
        Assert.NotEqual(first.ContentHash, changed.ContentHash);
        Assert.False(Positions(first.Model.SharedScene!, first.Animation!.ClipIndex)
            .SequenceEqual(Positions(changed.Model.SharedScene!, changed.Animation!.ClipIndex)));
        Assert.Equal(changed.ContentHash, Prepare(request).ContentHash);
    }

    /// <summary>Appearance edits invalidate the same selected-pose artwork without losing the selected animation or its provenance.</summary>
    [Fact]
    public async Task TextureChangesInvalidateSelectedAnimationArtwork()
    {
        var request = await WriteSources(Gr2RootPlacementFixture.Create());
        var first = Prepare(request);
        var timestamp = File.GetLastWriteTimeUtc(request.Path);
        await File.WriteAllBytesAsync(request.Path,
            GrannyModelSourceFixture.Encode(Gr2ModelAppearanceBuilderTests.TexturedModel(1, [0, 0, 255, 127])),
            TestContext.Current.CancellationToken);
        File.SetLastWriteTimeUtc(request.Path, timestamp);
        var changed = Prepare(request);
        Assert.NotEqual(first.ContentHash, changed.ContentHash);
        Assert.Equal(first.Animation, changed.Animation);
        Assert.Null(changed.IdleBinding);
        Assert.NotEqual(Assert.Single(first.Model.SharedScene!.Images).CopyContent(),
            Assert.Single(changed.Model.SharedScene!.Images).CopyContent());
    }

    /// <summary>Writes a tiny original-layout textured model and an explicitly chosen, independently authored animation file.</summary>
    private async Task<ModelPreviewRequest> WriteSources(byte[] animation)
    {
        var model = Path.Combine(_root, "actor.gr2");
        var clip = Path.Combine(_root, "selected.gr2");
        await File.WriteAllBytesAsync(model,
            GrannyModelSourceFixture.Encode(Gr2ModelAppearanceBuilderTests.TexturedModel(1)), TestContext.Current.CancellationToken);
        await File.WriteAllBytesAsync(clip, animation, TestContext.Current.CancellationToken);
        return new ModelPreviewRequest(ModelSource.Granny2, model, "actor", AnimationPath: clip);
    }

    /// <summary>Uses the production preparation entry point that the Models thumbnail worker invokes.</summary>
    private ModelThumbnailPreparation Prepare(ModelPreviewRequest request) =>
        ModelPreviewBuilder.PrepareThumbnail(request, _root, TestContext.Current.CancellationToken);

    /// <summary>Samples the chosen authored clip at zero or rest through Shared's actual indexed pose evaluator.</summary>
    private static Vector3[] Positions(ModelDocument scene, int? clipIndex)
    {
        var token = TestContext.Current.CancellationToken;
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
        if (clipIndex is { } clip) evaluator.EvaluateClip(pose, clip, 0, token);
        else evaluator.EvaluateRest(pose, token);
        return Enumerable.Range(0, pose.Instances.Count).SelectMany(index => pose.GetWorldPositions(index).ToArray()).ToArray();
    }
}
