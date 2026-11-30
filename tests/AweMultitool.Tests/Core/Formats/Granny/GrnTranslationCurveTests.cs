// SPDX-License-Identifier: 0BSD

using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Core.Formats.Mesh;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks external absolute position controls through preparation, native poses and retained export normalization.</summary>
public sealed class GrnTranslationCurveTests
{
    /// <summary>Degree and exact-knot policy reach both native and export channels without replacing source controls with keys.</summary>
    /// <param name="degree">The qualified numeric position degree.</param>
    /// <param name="time">A discriminating exact-knot or interior sample.</param>
    /// <param name="expected">The independently evaluated absolute X translation.</param>
    [Theory]
    [InlineData(0u, 1f, 20f)]
    [InlineData(0u, .75f, 20f)]
    [InlineData(1u, 1.25f, 35f)]
    [InlineData(1u, 2f, 80f)]
    [InlineData(2u, 1.25f, 26.25f)]
    public void ExternalCurvesDriveNumericPosesAndPreserveDuration(uint degree, float time, float expected)
    {
        var source = Source(degree, [.5f, 1, 1.5f], [new(10, 1, 2), new(20, 2, 3), new(50, 5, 6)]);
        var prepared = Prepare(source);
        Assert.Empty(prepared.Limitations);
        var animation = Assert.IsType<ModelSkeletalAnimation>(prepared.Animation);
        var original = Assert.Single(animation.Tracks);
        Assert.Equal(source.PositionTimes, original.Times);
        Assert.Equal(source.Positions, original.Translations);
        var curve = Assert.IsType<SceneGrannyCurve>(original.TranslationCurve);
        Assert.Equal((int)degree, curve.Degree);
        Assert.Equal(degree == 0 ? SceneGrannyKnotSelection.FirstAtOrAfter : SceneGrannyKnotSelection.FirstAfter, curve.KnotSelection);
        Assert.Equal(degree == 2 ? 1 : 0, curve.CurveDurationSeconds);
        foreach (var export in new[] { false, true })
        {
            var clips = ModelRigPreparation.SkeletalAnimations([animation], export, TestContext.Current.CancellationToken,
                export ? new HashSet<int> { 0 } : null);
            var clip = Assert.Single(clips);
            Assert.Equal(3, clip.DurationSeconds);
            var track = Assert.Single(clip.TransformTracks);
            Assert.Same(curve, track.GrannyCurve);
            Assert.Empty(track.Times);
            Assert.Empty(track.Values);
            Assert.Equal(SceneInterpolation.Granny, track.Interpolation);
            AssertPose(clip, time, expected);
        }
    }

    /// <summary>Singleton quadratic controls retain their degree and zero source span without inventing a duration.</summary>
    [Fact]
    public void SingletonQuadraticRemainsAnExactOwnedConstant()
    {
        var prepared = Prepare(Source(2, [.5f], [new(17, -0f, 5)]));
        Assert.Empty(prepared.Limitations);
        var animation = Assert.IsType<ModelSkeletalAnimation>(prepared.Animation);
        var curve = Assert.IsType<SceneGrannyCurve>(Assert.Single(animation.Tracks).TranslationCurve);
        Assert.Equal(2, curve.Degree);
        Assert.Equal(0, curve.CurveDurationSeconds);
        var clip = Assert.Single(ModelRigPreparation.SkeletalAnimations([animation], false, TestContext.Current.CancellationToken));
        AssertPose(clip, 2.5f, 17);
    }

    /// <summary>Compatibility snapshots copy inspection arrays and retain the already immutable typed payload.</summary>
    [Fact]
    public void PreparedCopiesKeepTypedPayloadAndIndependentInspectionKeys()
    {
        var original = Assert.IsType<ModelSkeletalAnimation>(Prepare(Source(1, [0, 1], [Vector3.Zero, Vector3.One])).Animation);
        var copied = GrannyPreparationCopy.Animation(original, TestContext.Current.CancellationToken);
        var before = Assert.Single(original.Tracks);
        var after = Assert.Single(copied.Tracks);
        Assert.Same(before.TranslationCurve, after.TranslationCurve);
        Assert.NotSame(before.Times, after.Times);
        Assert.NotSame(before.Translations, after.Translations);
        Assert.Equal(before.Times, after.Times);
        Assert.Equal(before.Translations, after.Translations);
    }

    /// <summary>Typed controls own their source and canceled preparation cannot publish a partially retained curve.</summary>
    [Fact]
    public void RetainedCurveOwnsInputsAndCancellationPreventsPublication()
    {
        float[] times = [0, 1];
        Vector3[] positions = [Vector3.Zero, Vector3.One];
        var source = Source(1, times, positions);
        var prepared = Prepare(source);
        var curve = Assert.IsType<SceneGrannyCurve>(Assert.Single(prepared.Animation!.Tracks).TranslationCurve);
        times[1] = 7;
        positions[1] = new Vector3(30);
        Assert.Equal(new float[] { 0, 1 }, curve.Times);
        Assert.Equal(new float[] { 0, 0, 0, 1, 1, 1 }, curve.ControlPoints);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var limitations = new List<string>();
        Assert.Throws<OperationCanceledException>(() => GrnTranslationCurvePreparation.TryCreate(source, 0,
            limitations, cancellation.Token, out _));
        Assert.Empty(limitations);
    }

    /// <summary>Self-contained bind-relative behavior retains its previous ordinary keys and does not adopt external policies.</summary>
    [Fact]
    public void SelfContainedPositionPolicyRemainsUnchanged()
    {
        var source = Source(2, [0, 1], [new(10, 0, 0), new(20, 0, 0)]);
        var prepared = GrnModelBuilder.PrepareAnimation([new ModelTrs(new Vector3(100, 0, 0), Quaternion.Identity, Vector3.One)],
            new GrnClip { Name = "self", Duration = 3, Tracks = [source] }, [0], true, [1], TestContext.Current.CancellationToken);
        var track = Assert.Single(Assert.IsType<ModelSkeletalAnimation>(prepared.Animation).Tracks);
        Assert.Null(track.TranslationCurve);
        Assert.Equal(new[] { new Vector3(100, 0, 0), new Vector3(110, 0, 0) }, track.Translations);
    }

    /// <summary>Typed clips with the same display name remain independent through the legacy export ordering route.</summary>
    [Fact]
    public void TypedClipIdentityAndDurationBypassLegacyCoalescing()
    {
        var first = Assert.IsType<ModelSkeletalAnimation>(Prepare(Source(0, [0, 1], [Vector3.Zero, Vector3.One])).Animation);
        var second = GrannyPreparationCopy.Animation(first, TestContext.Current.CancellationToken);
        second.Duration = 5;
        var clips = ModelRigPreparation.SkeletalAnimations([first, second], true, TestContext.Current.CancellationToken, new HashSet<int> { 0 });
        var ordered = AweExportAnimationClips.Create(new LegacyModelDocument { Name = "fixture" }, clips, null,
            TestContext.Current.CancellationToken, retainLegacyOrder: true);
        Assert.Equal(2, ordered.Count);
        Assert.Same(clips[0], ordered[0]);
        Assert.Same(clips[1], ordered[1]);
        Assert.Equal(3, ordered[0].DurationSeconds);
        Assert.Equal(5, ordered[1].DurationSeconds);
    }

    /// <summary>Another translation on the same target cannot silently override or linearize a retained source curve.</summary>
    [Fact]
    public void ConflictingTranslationTargetsRefuseCoalescing()
    {
        var animation = Assert.IsType<ModelSkeletalAnimation>(Prepare(Source(1, [0, 1], [Vector3.Zero, Vector3.One])).Animation);
        animation.Tracks.Add(new ModelBoneTrack(0, [0, 1], [Vector3.One, Vector3.Zero], null, null));
        Assert.Throws<InvalidDataException>(() => AweExportTransformTracks.Create(animation, TestContext.Current.CancellationToken));
        animation.Tracks.Reverse();
        Assert.Throws<InvalidDataException>(() => AweExportTransformTracks.Create(animation, TestContext.Current.CancellationToken));
    }

    /// <summary>Actual browser and disk exports lower source positions while preserving raw metadata and matrix sidecars.</summary>
    /// <param name="degree">The qualified step or quadratic source policy.</param>
    /// <param name="time">A sample away from an approximated step boundary.</param>
    /// <param name="expected">The independent absolute translation.</param>
    [Theory]
    [InlineData(0u, .75f, 20f)]
    [InlineData(2u, 1.25f, 26.25f)]
    public void ExportRoutesPreserveSourceCurveAndMatrixSidecar(uint degree, float time, float expected)
    {
        var token = TestContext.Current.CancellationToken;
        var animation = Assert.IsType<ModelSkeletalAnimation>(Prepare(Source(degree, [.5f, 1, 1.5f],
            [new(10, 1, 2), new(20, 2, 3), new(50, 5, 6)])).Animation);
        var sourceCurve = Assert.IsType<SceneGrannyCurve>(Assert.Single(animation.Tracks).TranslationCurve);
        var document = NativeLegacyGlbFixture.MatrixAnimation(ModelSourceKind.Granny1);
        animation.MatrixTracks.Add(document.SkeletalAnimations[0].MatrixTracks[0]);
        document.SkeletalAnimations.Clear();
        document.SkeletalAnimations.Add(animation);
        using var output = new ModelExportTestDirectory();
        var browser = GltfModelExporter.BuildBrowserGlbBytes(document, token);
        var saved = GltfModelExporter.Save(document, output.Root, "granny", token);
        Assert.Equal(1, browser.Triangles);
        Assert.Equal(1, saved.Triangles);
        foreach (var bytes in new[] { Assert.IsType<byte[]>(browser.GlbBytes), File.ReadAllBytes(Assert.IsType<string>(saved.OutputPath)) })
        {
            var jsonLength = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(12));
            using var json = JsonDocument.Parse(bytes.AsMemory(20, jsonLength));
            var extras = json.RootElement.GetProperty("extras");
            Assert.True(extras.TryGetProperty("aweMatrixAnimations", out _));
            Assert.True(extras.TryGetProperty("multitoolMatrixAnimations", out _));
            var retained = extras.GetProperty("multitoolAnimationMetadata").GetProperty("clips")[0]
                .GetProperty("transformTracks")[0].GetProperty("grannyCurve");
            Assert.Equal((int)degree, retained.GetProperty("degree").GetInt32());
            Assert.Equal(sourceCurve.KnotSelection.ToString(), retained.GetProperty("knotSelection").GetString());
            Assert.Equal(sourceCurve.Times, retained.GetProperty("times").EnumerateArray().Select(static item => item.GetSingle()));
            Assert.Equal(sourceCurve.ControlPoints, retained.GetProperty("controlPoints").EnumerateArray().Select(static item => item.GetSingle()));
            var imported = Assert.IsType<ModelDocument>(ModelPreviewPreparation.FromGlb(bytes, "granny", "granny.glb", token).SharedScene);
            var evaluator = new ScenePoseEvaluator(imported, token);
            var workspace = evaluator.CreateWorkspace(imported.DefaultSceneIndex, token);
            evaluator.EvaluateClip(workspace, 0, time, token);
            Assert.InRange(MathF.Abs(workspace.WorldMatrices.Span[0].M41 - expected), 0, .0005f);
        }
        Assert.Equal(3, animation.Duration);
        Assert.Same(sourceCurve, Assert.Single(animation.Tracks).TranslationCurve);
    }

    /// <summary>Unqualified source layouts produce explicit limitations instead of ordinary linear fallback tracks.</summary>
    [Fact]
    public void UnsupportedOrMalformedPositionLayoutsRemainExplicit()
    {
        var cases = new[]
        {
            Source(3, [0, 1], [Vector3.Zero, Vector3.One]),
            Source(1, [0, 1], [Vector3.Zero, Vector3.One], 0),
            Source(0, [0, 0], [Vector3.Zero, Vector3.One]),
            Source(2, [0, .5f, .5f], [Vector3.Zero, Vector3.One, Vector3.UnitX]),
            Source(1, [1, 0], [Vector3.Zero, Vector3.One]),
            Source(1, [0, float.NaN], [Vector3.Zero, Vector3.One]),
            Source(1, [0, 1], [Vector3.Zero, new(float.PositiveInfinity, 0, 0)]),
            Source(2, [-float.MaxValue, float.MaxValue], [Vector3.Zero, Vector3.One])
        };
        foreach (var source in cases)
        {
            var prepared = Prepare(source);
            Assert.Single(prepared.Limitations);
            Assert.Null(prepared.Animation);
        }
    }

    /// <summary>The production parser retains the curve factory type even when that type has no executable position policy.</summary>
    /// <param name="curveType">The exact encoded factory identifier.</param>
    [Theory]
    [InlineData(1u)]
    [InlineData(17u)]
    public void DecoderRetainsCurveFactoryType(uint curveType)
    {
        var bytes = GrnQuadraticRuntimeFixture.Container(1, [0, 1], [Matrix4x4.Identity, Matrix4x4.Identity]);
        var section = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(0x68)));
        var payload = section + checked((int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(section + 20)));
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(payload + 8), curveType);
        var clip = Assert.IsType<GrnClip>(GrnAnimation.Decode(GrannyFile.Parse(bytes, "type.grn"), "type"));
        Assert.Equal(curveType, Assert.Single(clip.Tracks).CurveType);
    }

    /// <summary>Creates one decoded position channel without incidental orientation or scale curves.</summary>
    private static GrnBoneCurves Source(uint degree, float[] times, Vector3[] positions, uint curveType = 1) => new()
    {
        CurveType = curveType,
        PositionDegree = degree,
        PositionTimes = times,
        Positions = positions,
        OrientationTimes = [],
        Orientations = [],
        ScaleTimes = [],
        Scales = []
    };

    /// <summary>Uses production external preparation with a deliberately different model bind translation.</summary>
    private static GrnAnimationPreparation Prepare(GrnBoneCurves source) => GrnModelBuilder.PrepareAnimation(
        [new ModelTrs(new Vector3(100, 0, 0), Quaternion.Identity, Vector3.One)],
        new GrnClip { Name = "same", Duration = 3, Tracks = [source] }, [0], false, [1], TestContext.Current.CancellationToken);

    /// <summary>Evaluates the actual normalized scene pose twice to detect source-relative or accumulating transforms.</summary>
    private static void AssertPose(SceneAnimation clip, float seconds, float expected)
    {
        var scene = new ModelDocument("fixture", "position", [new SceneDefinition("scene", [0])],
            [new SceneNode("bone", new SceneTrs(new Vector3(100, 0, 0), Quaternion.Identity, Vector3.One))], [], animations: [clip]);
        var token = TestContext.Current.CancellationToken;
        var evaluator = new ScenePoseEvaluator(scene, token);
        var workspace = evaluator.CreateWorkspace(0, token);
        evaluator.EvaluateClip(workspace, 0, seconds, token);
        Assert.Equal(expected, workspace.WorldMatrices.Span[0].M41);
        evaluator.EvaluateRest(workspace, token);
        evaluator.EvaluateClip(workspace, 0, seconds, token);
        Assert.Equal(expected, workspace.WorldMatrices.Span[0].M41);
    }
}
