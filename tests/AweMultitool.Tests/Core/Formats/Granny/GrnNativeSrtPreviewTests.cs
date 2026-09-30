// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks selected native SRT clips and explicit compatibility fallback through actual preview preparation.</summary>
public sealed class GrnNativeSrtPreviewTests
{
    /// <summary>The file loader retains a selected clip with absent channels without inventing motion or rejecting its clock.</summary>
    [Fact]
    public async Task SelectedEmptyExternalClipLoadsWithItsClockAndUnchangedRestPose()
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var (modelBytes, animationBytes) = GrnSrtAnimationPreparationTests.Pair(allAbsent: true);
        var modelPath = Path.Combine(directory.Root, "model.grn");
        var animationPath = Path.Combine(directory.Root, "empty.grn");
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(modelPath, modelBytes, token);
        await File.WriteAllBytesAsync(animationPath, animationBytes, token);

        var prepared = Assert.IsType<ModelPreviewPreparation>(GrannyModelLoader.LoadPrepared(modelPath,
            new GrannyTextureLibrary(directory.Root), animationPath: animationPath, cancellationToken: token));
        Assert.True(prepared.HasContent);
        Assert.Null(prepared.Document);
        var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
        var clip = Assert.Single(scene.Animations);
        Assert.Equal("empty", clip.Name);
        Assert.Equal(0f, clip.DurationSeconds);
        Assert.Empty(clip.TransformTracks);
        Assert.Empty(clip.MatrixTracks);
        Assert.Empty(clip.MorphTracks);
        var clock = Assert.IsType<SceneAnimationClock>(clip.Clock);
        Assert.Equal(SceneAnimationCycle.Clamp, clock.Cycle);
        Assert.Equal(0f, clock.StartSeconds);
        Assert.Equal(0f, clock.StopSeconds);
        var evaluator = new ScenePoseEvaluator(scene, token);
        var workspace = evaluator.CreateWorkspace(0, token);
        evaluator.EvaluateRest(workspace, token);
        var rest = workspace.WorldMatrices.ToArray();
        evaluator.EvaluateClip(workspace, 0, 1f, token);
        Assert.Equal(rest, workspace.WorldMatrices.ToArray());
        Assert.Equal(modelBytes, await File.ReadAllBytesAsync(modelPath, token));
        Assert.Equal(animationBytes, await File.ReadAllBytesAsync(animationPath, token));
    }

    /// <summary>A timing-only selection must still match exact authored skeleton parents before preview admission.</summary>
    [Fact]
    public async Task SelectedEmptyClipCannotBypassAuthoredParentValidation()
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var (modelBytes, animationBytes) = GrnSrtAnimationPreparationTests.Pair(incompatibleParent: true, allAbsent: true);
        var modelPath = Path.Combine(directory.Root, "model.grn");
        var animationPath = Path.Combine(directory.Root, "mismatched-empty.grn");
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(modelPath, modelBytes, token);
        await File.WriteAllBytesAsync(animationPath, animationBytes, token);

        Assert.Throws<InvalidDataException>(() => GrannyModelLoader.LoadPrepared(modelPath,
            new GrannyTextureLibrary(directory.Root), animationPath: animationPath, cancellationToken: token));
    }

    /// <summary>Native rig failure remains explicit while preview preparation preserves existing legacy content and the reason.</summary>
    [Fact]
    public void SingularNativeBindRefusesBuildButRetainsDiagnosticLegacyPreview()
    {
        var (modelBytes, animationBytes) = GrnSrtAnimationPreparationTests.Pair();
        var originalBytes = modelBytes.ToArray();
        var model = SingularFirstBind(GrannyFile.Parse(modelBytes, "model.grn"));
        var animation = GrannyFile.Parse(animationBytes, "external-idle.grn");
        var token = TestContext.Current.CancellationToken;
        var parts = Assert.IsType<GrnPreparedModel>(GrnModelBuilder.PrepareModel(model, "model",
            animation: animation, cancellationToken: token));
        Assert.NotNull(parts.Animation.SrtSources);
        Assert.Empty(parts.Animation.SrtLimitations);

        var refusal = Assert.Throws<NotSupportedException>(() => GrnModelAppearanceBuilder.Build(model, animation,
            "model", cancellationToken: token));
        Assert.Contains("singular native bind", refusal.Message, StringComparison.Ordinal);
        var prepared = Assert.IsType<ModelPreviewPreparation>(GrnModelAppearanceBuilder.Prepare(model, animation,
            "model", null, false, "fixture:model", "fixture:clip", token));
        Assert.True(prepared.HasContent);
        Assert.Null(prepared.SharedScene);
        var legacy = Assert.IsType<LegacyModelDocument>(prepared.Document);
        Assert.Contains(refusal.Message, legacy.NativePreviewLimitations);
        Assert.NotEmpty(legacy.Meshes);
        Assert.NotEmpty(legacy.SkeletalAnimations);
        Assert.Equal(originalBytes, modelBytes);
    }

    /// <summary>Copies one raw bind with zero scale while preserving the real parsed metadata, geometry and borrowed input bytes.</summary>
    /// <param name="source">The complete parser fixture to copy.</param>
    /// <returns>An independently owned singular bone payload within the unchanged source record structure.</returns>
    private static GrannyFile SingularFirstBind(GrannyFile source)
    {
        var body = Assert.IsType<GrannySection>(source.Body);
        var records = body.Records.ToList();
        var index = records.FindIndex(record => record.Code == 0x0506);
        Assert.True(index >= 0);
        var original = records[index];
        var payload = original.Payload.ToArray();
        payload.AsSpan(32, 9 * sizeof(float)).Clear();
        records[index] = new GrannyRecord
        {
            Tag = original.Tag,
            DescendantCount = original.DescendantCount,
            Payload = payload
        };
        return new GrannyFile
        {
            Name = source.Name,
            Sections = source.Sections.Select(section => ReferenceEquals(section, body)
                ? new GrannySection { Tag = body.Tag, Records = records } : section).ToArray()
        };
    }
}
