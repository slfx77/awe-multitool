// SPDX-License-Identifier: 0BSD

using System.Numerics;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks explicit native capability fallback without substituting compatibility arithmetic into a native scene.</summary>
public sealed class Gr2ModelPreparationFallbackTests
{
    private const string ControllerRefusal = "Granny 2 group 0 accumulation flags 0x00000004 require qualified root-motion handling.";

    /// <summary>Both preparation entry points retain the original compatibility clip and exact new native refusal.</summary>
    /// <param name="parsedAnimation">Whether preparation consumes the parsed clip tree instead of its semantic records.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ControllerRefusalRetainsCompatibilityPreparation(bool parsedAnimation)
    {
        var token = TestContext.Current.CancellationToken;
        var model = Model(true);
        var animation = Animation(4);
        var clips = Gr2AnimationReader.Read(animation);
        var parts = Assert.IsType<Gr2PreparedModel>(Gr2ModelBuilder.PrepareModel(model, "fallback",
            sourceAnimations: clips, cancellationToken: token));
        Assert.Empty(parts.NativePreviewLimitations);
        Assert.Equal(ControllerRefusal, Assert.Throws<NotSupportedException>(() => Gr2NativeSrtRig.Prepare(parts, token)).Message);
        var expected = parts.ToLegacyDocument(token);

        var prepared = Assert.IsType<ModelPreviewPreparation>(parsedAnimation
            ? Gr2ModelAppearanceBuilder.Prepare(model, animation, "fallback", null, null, null, token)
            : Gr2ModelAppearanceBuilder.Prepare(model, "fallback", animations: clips, cancellationToken: token));
        Assert.Null(prepared.SharedScene);
        var actual = Assert.IsType<LegacyModelDocument>(prepared.Document);
        Assert.Equal(ControllerRefusal, Assert.Single(actual.NativePreviewLimitations));
        Assert.True(prepared.HasContent);
        Assert.Equal(2, prepared.Frames);
        AssertClip(Assert.Single(expected.SkeletalAnimations), Assert.Single(actual.SkeletalAnimations));
        Assert.Empty(parts.NativePreviewLimitations);
        Assert.Empty(expected.NativePreviewLimitations);
    }

    /// <summary>Strict native construction and structural inspection continue to expose unqualified root-motion behavior.</summary>
    /// <param name="inspection">Whether the direct structural inspection entry point is selected.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DirectNativeEntryPointsRetainRefusal(bool inspection)
    {
        var token = TestContext.Current.CancellationToken;
        var model = Model(true);
        var clips = Gr2AnimationReader.Read(Animation(4));
        var failure = Assert.Throws<NotSupportedException>(() =>
        {
            if (inspection)
                Gr2ModelAppearanceBuilder.Inspect(model, "strict", static _ => [], clips, null, null, token);
            else
                Gr2ModelAppearanceBuilder.Build(model, "strict", animations: clips, cancellationToken: token);
        });
        Assert.Equal(ControllerRefusal, failure.Message);
    }

    /// <summary>Cancellation propagates instead of publishing the otherwise available compatibility preparation.</summary>
    [Fact]
    public void CancellationIsNotConvertedToFallback()
    {
        var model = Model(true);
        var animation = Animation();
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        var failure = Assert.Throws<OperationCanceledException>(() => Gr2ModelAppearanceBuilder.Prepare(model,
            animation, "canceled", null, null, null, canceled.Token));
        Assert.Equal(canceled.Token, failure.CancellationToken);
        var clips = Gr2AnimationReader.Read(animation);
        Assert.Throws<OperationCanceledException>(() => Gr2ModelAppearanceBuilder.Prepare(model, "canceled",
            animations: clips, cancellationToken: canceled.Token));
    }

    /// <summary>Malformed original placement data remains a source error even when preview preparation supports fallback.</summary>
    [Fact]
    public void NonfiniteSourceDataIsNotConvertedToFallback()
    {
        var placement = Matrix4x4.Identity;
        placement.M11 = float.NaN;
        var model = Gr2BindShearFixture.Create(true, Matrix4x4.Identity, modelPlacement: placement,
            includeEmptyTextures: true);
        var failure = Assert.Throws<InvalidDataException>(() => Gr2ModelAppearanceBuilder.Prepare(model, Animation(),
            "malformed", null, null, null, TestContext.Current.CancellationToken));
        Assert.Contains("non-finite", failure.Message, StringComparison.Ordinal);
    }

    /// <summary>Qualified controller flags retain native playback whether original model/group placements match or differ.</summary>
    /// <param name="differentPlacement">Whether only the model contains a nonidentity scale/shear placement.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QualifiedSourceStillPublishesNativeScene(bool differentPlacement)
    {
        var prepared = Assert.IsType<ModelPreviewPreparation>(Gr2ModelAppearanceBuilder.Prepare(Model(differentPlacement),
            Animation(), "qualified", null, null, null, TestContext.Current.CancellationToken));
        Assert.Null(prepared.Document);
        Assert.Null(prepared.NativeUnsupportedReason);
        Assert.Equal(2, prepared.Frames);
        var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
        Assert.Contains(scene.Nodes, static node => node.Granny2Transform is not null);
        var clip = Assert.Single(scene.Animations);
        Assert.Equal("root-placement", clip.Name);
        Assert.Equal(2f, clip.DurationSeconds);
        var track = Assert.Single(clip.MatrixTracks);
        Assert.Equal(SceneMatrixInterpolation.Granny2Srt, track.Interpolation);
        Assert.NotNull(track.Granny2Srt);
    }

    /// <summary>Creates the existing parsed triangle model with either matching or explicitly different placement.</summary>
    /// <param name="differentPlacement">Whether the model alone contains the fixture's authored placement shear.</param>
    /// <returns>The unchanged reflected fixture, including the empty texture domain needed by inspection.</returns>
    private static Gr2TypeTree Model(bool differentPlacement) => Gr2BindShearFixture.Create(true, Matrix4x4.Identity,
        shearedPlacement: differentPlacement, includeEmptyTextures: true);

    /// <summary>Parses the existing two-sample root clip with an original identity group placement.</summary>
    /// <param name="accumulationFlags">The original group controller flags.</param>
    /// <returns>An independent parsed animation source with duration two seconds.</returns>
    private static Gr2TypeTree Animation(int accumulationFlags = 0) => Gr2TypeTree.Parse(Gr2Container.Parse(
        Gr2RootPlacementFixture.Create(accumulationFlags: accumulationFlags), "idle.gr2"));

    /// <summary>Checks compatibility animation retention without asserting a native graph or export interpretation.</summary>
    /// <param name="expected">The source owner's existing independent compatibility projection.</param>
    /// <param name="actual">The fallback's copied clip.</param>
    private static void AssertClip(ModelSkeletalAnimation expected, ModelSkeletalAnimation actual)
    {
        Assert.NotSame(expected, actual);
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.Duration, actual.Duration);
        Assert.NotSame(expected.TransformBases, actual.TransformBases);
        Assert.Equal(expected.TransformBases.Count, actual.TransformBases.Count);
        for (var index = 0; index < expected.TransformBases.Count; index++)
        {
            var before = expected.TransformBases[index];
            var after = actual.TransformBases[index];
            Assert.Equal(before.NodeIndex, after.NodeIndex);
            Assert.Equal(before.PostTransform, after.PostTransform);
        }
        Assert.Equal(expected.Tracks.Count, actual.Tracks.Count);
        for (var index = 0; index < expected.Tracks.Count; index++)
        {
            var before = expected.Tracks[index];
            var after = actual.Tracks[index];
            Assert.Equal(before.NodeIndex, after.NodeIndex);
            Assert.Equal(before.Times, after.Times);
            Assert.Equal(before.Translations, after.Translations);
            Assert.Equal(before.Rotations, after.Rotations);
            Assert.Equal(before.Scales, after.Scales);
        }
        Assert.Equal(expected.MatrixTracks.Count, actual.MatrixTracks.Count);
        for (var index = 0; index < expected.MatrixTracks.Count; index++)
        {
            var before = expected.MatrixTracks[index];
            var after = actual.MatrixTracks[index];
            Assert.Equal(before.NodeIndex, after.NodeIndex);
            Assert.Equal(before.Interpolation, after.Interpolation);
            Assert.Equal(before.CurveDurationSeconds, after.CurveDurationSeconds);
            Assert.Equal(before.Times, after.Times);
            Assert.Equal(before.Matrices, after.Matrices);
        }
    }
}
