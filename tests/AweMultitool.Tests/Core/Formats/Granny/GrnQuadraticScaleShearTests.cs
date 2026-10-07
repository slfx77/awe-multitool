// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Core.Formats.Mesh;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks Granny 1 quadratic source decoding, production normalization, skin deformation and retained GLB playback.</summary>
public sealed class GrnQuadraticScaleShearTests
{
    /// <summary>Authored degree-two controls reach the native shared sampler and roundtrip without resampling or losing shear.</summary>
    /// <param name="layout">The independently measured source knot/control layout.</param>
    [Theory]
    [InlineData("two")]
    [InlineData("three")]
    [InlineData("four")]
    [InlineData("repeated")]
    [InlineData("nonzero")]
    public void RuntimeMatricesSurviveParserNormalizationSkinAndGlb(string layout)
    {
        var (times, controls) = GrnQuadraticRuntimeFixture.Input(layout);
        var source = GrannyFile.Parse(GrnQuadraticRuntimeFixture.Container(2, times, controls), layout + ".grn");
        var clip = Assert.IsType<GrnClip>(GrnAnimation.Decode(source, layout));
        var decoded = Assert.Single(clip.Tracks);
        Assert.Equal(5u, decoded.ObjectId);
        Assert.Equal(2u, decoded.ScaleShearDegree);
        Assert.Equal(times, decoded.ScaleTimes);
        Assert.Equal(controls, decoded.ScaleShearMatrices);
        Assert.Equal(1, clip.Duration);

        var prepared = Prepare(clip);
        Assert.Empty(prepared.Limitations);
        var model = Assert.IsType<ModelSkeletalAnimation>(prepared.Animation);
        var authored = Assert.Single(model.MatrixTracks);
        Assert.Equal(ModelKeyframeInterpolation.QuadraticGranny2, authored.Interpolation);
        Assert.Equal(times[^1] - times[0], authored.CurveDurationSeconds);
        Assert.Equal(times, authored.Times);
        Assert.Equal(controls, authored.Matrices);

        var document = NativeLegacyGlbFixture.MatrixAnimation(ModelSourceKind.Granny1);
        document.SkeletalAnimations.Clear();
        document.SkeletalAnimations.Add(model);
        var token = TestContext.Current.CancellationToken;
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForNative(document, out var scene, out var reason, token), reason);
        AssertSamples(Assert.IsType<ModelDocument>(scene), layout, times, controls);

        var (bytes, triangles) = GltfModelExporter.BuildBrowserGlbBytes(document, token);
        Assert.Equal(1, triangles);
        var glb = Assert.IsType<byte[]>(bytes);
        var jsonLength = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(glb.AsSpan(12));
        using var json = JsonDocument.Parse(glb.AsMemory(20, jsonLength));
        var extras = json.RootElement.GetProperty("extras");
        Assert.Equal("Granny1", extras.GetProperty("multitoolSceneSource").GetProperty("format").GetString());
        Assert.False(extras.TryGetProperty("aweExportLimitations", out _));
        var matrixMetadata = extras.GetProperty("aweMatrixAnimations").GetProperty("clips")[0].GetProperty("tracks")[0];
        Assert.Equal("GRANNY2_QUADRATIC", matrixMetadata.GetProperty("interpolation").GetString());
        Assert.Equal(times[^1] - times[0], matrixMetadata.GetProperty("curveDuration").GetSingle());
        var roundtrip = ModelPreviewPreparation.FromGlb(glb, layout, layout + ".glb", token);
        Assert.Same(glb, roundtrip.GetGlb(token).Glb);
        Assert.Null(roundtrip.NativeUnsupportedReason);
        var imported = Assert.IsType<ModelDocument>(roundtrip.SharedScene);
        Assert.True(NativeGlbAdmission.TryAdmit(imported, imported.DefaultSceneIndex, true, out reason, token), reason);
        AssertSamples(imported, layout, times, controls);
    }

    /// <summary>Degenerate or nonfinite varying intervals are disclosed instead of falling into an unverified terminal policy.</summary>
    /// <param name="first">The source interval start.</param><param name="last">The source interval end.</param>
    [Theory]
    [InlineData(.5f, .5f)]
    [InlineData(0f, float.PositiveInfinity)]
    [InlineData(-float.MaxValue, float.MaxValue)]
    public void InvalidOrUnqualifiedVaryingIntervalIsNotPublished(float first, float last)
    {
        var source = GrannyFile.Parse(GrnQuadraticRuntimeFixture.Container(2, [first, last],
            [Matrix4x4.Identity, Matrix4x4.CreateScale(2)]), "interval.grn");
        var prepared = Prepare(Assert.IsType<GrnClip>(GrnAnimation.Decode(source, "interval")));
        Assert.Contains("nonpositive or nonfinite knot interval", Assert.Single(prepared.Limitations));
        Assert.Empty(Assert.IsType<ModelSkeletalAnimation>(prepared.Animation).MatrixTracks);
    }

    /// <summary>A valid cardinality does not authorize unsupported degree-three evaluation.</summary>
    [Fact]
    public void FourControlDegreeThreeRemainsUnsupported()
    {
        var (times, controls) = GrnQuadraticRuntimeFixture.Input("four");
        var source = GrannyFile.Parse(GrnQuadraticRuntimeFixture.Container(3, times, controls), "cubic.grn");
        var prepared = Prepare(Assert.IsType<GrnClip>(GrnAnimation.Decode(source, "cubic")));
        Assert.Contains("degree-3", Assert.Single(prepared.Limitations));
        Assert.Empty(Assert.IsType<ModelSkeletalAnimation>(prepared.Animation).MatrixTracks);
    }

    /// <summary>Explicit local readback connects the actual native-input bytes to production parsing and normalization.</summary>
    /// <param name="layout">The private derivative identified by its exact input hash.</param>
    [Theory(Explicit = true)]
    [InlineData("two")]
    [InlineData("three")]
    [InlineData("four")]
    [InlineData("repeated")]
    [InlineData("nonzero")]
    public void PrivateOracleContainerMatchesNormalizedTrack(string layout)
    {
        var directory = Environment.GetEnvironmentVariable("AWT_GRANNY1_ORACLE_EVIDENCE")
            ?? throw new InvalidOperationException("Set AWT_GRANNY1_ORACLE_EVIDENCE to the local Granny1Abi20260929 evidence directory.");
        var suffix = layout == "three" ? "longclip" : layout;
        var bytes = File.ReadAllBytes(Path.Combine(directory, "controlled-degree2-" + suffix + ".grn"));
        Assert.Equal(GrnQuadraticRuntimeFixture.InputHash(layout), Convert.ToHexStringLower(SHA256.HashData(bytes)));
        var source = GrannyFile.Parse(bytes, layout + ".grn");
        var clip = Assert.IsType<GrnClip>(GrnAnimation.Decode(source, layout));
        Assert.Equal(29, clip.Tracks.Count);
        Assert.Equal(1, clip.Duration);
        var (times, controls) = GrnQuadraticRuntimeFixture.Input(layout);
        Assert.Equal(5u, clip.Tracks[0].ObjectId);
        Assert.Equal(times, clip.Tracks[0].ScaleTimes);
        Assert.Equal(controls, clip.Tracks[0].ScaleShearMatrices);
        var prepared = Prepare(clip);
        Assert.Empty(prepared.Limitations);
        var normalized = Assert.Single(ModelRigPreparation.SkeletalAnimations(
            [Assert.IsType<ModelSkeletalAnimation>(prepared.Animation)], false, TestContext.Current.CancellationToken));
        var track = Assert.Single(normalized.MatrixTracks);
        Assert.Equal(times[^1] - times[0], track.CurveDurationSeconds);
        Assert.Equal(times, track.Times);
        Assert.Equal(controls, track.Matrices);
        var curve = new SceneMatrixCurve(track, TestContext.Current.CancellationToken);
        foreach (var sample in GrnQuadraticRuntimeFixture.Samples(layout))
            AssertMatrix(curve.Sample(sample[0], TestContext.Current.CancellationToken), sample, GrnQuadraticRuntimeFixture.MaximumObservedError(layout));
    }

    /// <summary>Maps the selected source track to the existing matrix child through the production builder.</summary>
    /// <param name="clip">The production decoder's clip, including its independent duration.</param>
    /// <returns>The retained source channels and explicit limitations.</returns>
    private static GrnAnimationPreparation Prepare(GrnClip clip) => GrnModelBuilder.PrepareAnimation(
        [new ModelTrs(Vector3.Zero, Quaternion.Identity, Vector3.One)], clip, [0], false, [1], TestContext.Current.CancellationToken);

    /// <summary>Checks exact controls, sampled matrices and actual weighted vertex positions without accumulating deformation.</summary>
    /// <param name="scene">The normalized source or roundtripped scene.</param><param name="layout">Measured layout identifier.</param>
    /// <param name="times">Original source knots.</param><param name="controls">Original source matrices.</param>
    private static void AssertSamples(ModelDocument scene, string layout, float[] times, Matrix4x4[] controls)
    {
        var animation = Assert.Single(scene.Animations);
        Assert.Equal(1, animation.DurationSeconds);
        var track = Assert.Single(animation.MatrixTracks);
        Assert.Equal(SceneMatrixInterpolation.QuadraticGranny2, track.Interpolation);
        Assert.Equal(times[^1] - times[0], track.CurveDurationSeconds);
        Assert.Equal(times, track.Times);
        Assert.Equal(controls, track.Matrices);
        var curve = new SceneMatrixCurve(track, TestContext.Current.CancellationToken);
        var tolerance = GrnQuadraticRuntimeFixture.MaximumObservedError(layout);
        var samples = GrnQuadraticRuntimeFixture.Samples(layout);
        var token = TestContext.Current.CancellationToken;
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, 1024 * 1024, token);
        foreach (var sample in samples.Concat(samples.Take(3)))
        {
            AssertMatrix(curve.Sample(sample[0]), sample, tolerance);
            if (sample[0] < 0) continue; // The application presentation clock remains nonnegative.
            evaluator.EvaluateClip(pose, 0, sample[0], token);
            var expected = Matrix4x4.Transpose(GrnQuadraticRuntimeFixture.Matrix(sample.AsSpan(1)));
            Vector3[] positions = [new(-1, -1, 0), new(1, -1, 0), new(0, 1, 0)];
            var deformed = pose.GetWorldPositions(0).Span;
            Assert.Equal(positions.Length, deformed.Length);
            for (var vertex = 0; vertex < positions.Length; vertex++)
            {
                var value = Vector3.Transform(positions[vertex], expected);
                Assert.InRange(MathF.Abs(value.X - deformed[vertex].X), 0, tolerance * 4);
                Assert.InRange(MathF.Abs(value.Y - deformed[vertex].Y), 0, tolerance * 4);
                Assert.InRange(MathF.Abs(value.Z - deformed[vertex].Z), 0, tolerance * 4);
            }
        }
    }

    /// <summary>Compares all nine source components with the native column-presentation output.</summary>
    /// <param name="actual">The production sampler result.</param><param name="sample">Time plus measured native matrix.</param>
    /// <param name="tolerance">Observed finite-fixture error, not a general export certificate.</param>
    private static void AssertMatrix(Matrix4x4 actual, float[] sample, float tolerance)
    {
        ReadOnlySpan<float> transposed = [actual.M11, actual.M21, actual.M31,
            actual.M12, actual.M22, actual.M32, actual.M13, actual.M23, actual.M33];
        for (var component = 0; component < 9; component++)
            Assert.InRange(MathF.Abs(transposed[component] - sample[component + 1]), 0, tolerance);
    }
}
