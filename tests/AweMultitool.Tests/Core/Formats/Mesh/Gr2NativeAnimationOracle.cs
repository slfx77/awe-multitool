// SPDX-License-Identifier: 0BSD
using System.Numerics;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Tests.Core.Formats.Granny;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks the authored two-bone triangle against fixture-specific animation values, independently of compatibility rigs.</summary>
internal static class Gr2NativeAnimationOracle
{
    private static readonly float[] RootTimes = [0, .125f, .5f, 1.5f, 2, 0];
    private static readonly float[] QuadraticTimes = [0, .125f, .5f, 1.5f, 2, 3, .5f, 0];
    private static readonly float[] QuadraticKnots = [-.5f, .5f, .5f, 3];
    private static readonly int[] RootChildren = [1];
    private static readonly int[] PlacementChildren = [0, 2];
    private static readonly int[] BasisChildren = [3];
    private static readonly int[] JointIndices = [0, 1];
    private const float Tolerance = .0001f;

    /// <summary>Creates complete source clips without changing the separate compatibility fixture used by other tests.</summary>
    /// <param name="quadratic">Selects the child scale/shear clip instead of the serialized sparse root fixture.</param>
    /// <returns>One original clip with an explicit raw group placement and source curves covering its advertised duration.</returns>
    internal static IReadOnlyList<Gr2AnimationClip> CreateClips(bool quadratic)
    {
        if (!quadratic)
            return Gr2AnimationReader.Read(Gr2TypeTree.Parse(Gr2Container.Parse(Gr2RootPlacementFixture.Create(), "idle.gr2")));
        var emptyPosition = Gr2AnimationCurveFixture.ReadCurve(0, [], [], 3);
        var emptyRotation = Gr2AnimationCurveFixture.ReadCurve(0, [], [], 4);
        var group = new Gr2AnimationTrackGroup("Bone_00", Matrix4x4.Identity,
            [new Gr2TransformTrack("Bone_28", emptyPosition, emptyRotation,
                Gr2QuadraticMatrixFixture.Curve(QuadraticKnots))])
        {
            RawInitialPlacement = new SceneGranny2Frame(SceneGrannySrt.Identity,
                SceneGranny2TransformComponents.Translation | SceneGranny2TransformComponents.Rotation |
                SceneGranny2TransformComponents.ScaleShear, SceneGranny2Precision.Pc24)
        };
        return [new Gr2AnimationClip("idle.gr2: clip[0]", "quadratic shear", 3, 1f / 30, [group])];
    }

    /// <summary>Requires the exact native channel and two-bone identities, then checks local and world matrices at an interior time.</summary>
    /// <param name="scene">The direct native preparation, before export can lower its channel representation.</param>
    /// <param name="quadratic">Whether the fixture animates child shear or root translation/rotation.</param>
    internal static void AssertChannels(ModelDocument scene, bool quadratic)
    {
        Assert.Equal(5, scene.Nodes.Count);
        Assert.Equal("Bone_00", scene.Nodes[0].Name);
        Assert.Equal("Bone_28", scene.Nodes[1].Name);
        Assert.Equal(RootChildren, scene.Nodes[0].Children);
        Assert.Empty(scene.Nodes[1].Children);
        Assert.Equal(PlacementChildren, scene.Nodes[3].Children);
        Assert.Equal(BasisChildren, scene.Nodes[4].Children);
        var skin = Assert.Single(scene.Skins);
        Assert.Equal(JointIndices, skin.JointNodeIndices);
        foreach (var matrix in skin.InverseBindMatrices) Assert.Equal(Matrix4x4.Identity, matrix);
        var clip = Assert.Single(scene.Animations);
        Assert.Equal(quadratic ? 3f : 2f, clip.DurationSeconds);
        Assert.Empty(clip.TransformTracks);
        Assert.Empty(clip.TransformBases);
        var track = Assert.Single(clip.MatrixTracks);
        Assert.Equal(quadratic ? 1 : 0, track.NodeIndex);
        Assert.Equal(SceneMatrixInterpolation.Granny2Srt, track.Interpolation);
        Assert.Empty(track.Times);
        Assert.Empty(track.Matrices);
        var source = Assert.IsType<SceneGranny2SrtCurve>(track.Granny2Srt);
        Assert.Equal(SceneGranny2Precision.Pc53, source.BindingPrecision);
        Assert.Equal(SceneGranny2Precision.Pc24, source.SamplingPrecision);
        Assert.Equal(SceneGranny2QuaternionMode.Keep, source.QuaternionMode);
        if (quadratic) AssertQuadraticSource(source);
        else AssertRootSource(source);

        var token = TestContext.Current.CancellationToken;
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
        evaluator.EvaluateClip(pose, 0, 1.5f, token);
        var rootLocal = quadratic ? RootRest() : ExpectedLocal(false, 1.5f);
        AssertMatrix(rootLocal, pose.LocalMatrices.Span[0]);
        AssertMatrix(quadratic ? ExpectedLocal(true, 1.5f) : Matrix4x4.Identity, pose.LocalMatrices.Span[1]);
        AssertMatrix(quadratic ? RootRestWorld() : ExpectedWorld(false, 1.5f), pose.WorldMatrices.Span[0]);
        AssertMatrix(ExpectedWorld(quadratic, 1.5f), pose.WorldMatrices.Span[1]);
    }

    /// <summary>Checks native or exported triangle positions against analytical fixture values through forward and backward seeks.</summary>
    /// <param name="scene">The direct scene or independently reopened file export; neither supplies expected values.</param>
    /// <param name="quadratic">Selects the known source curve and its complete playback interval.</param>
    internal static void AssertReplay(ModelDocument scene, bool quadratic)
    {
        var token = TestContext.Current.CancellationToken;
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
        Assert.Single(pose.Instances);
        Vector3[]? initial = null;
        foreach (var time in quadratic ? QuadraticTimes : RootTimes)
        {
            evaluator.EvaluateClip(pose, 0, time, token);
            var positions = pose.GetWorldPositions(0).Span;
            Assert.Equal(3, positions.Length);
            var expected = ExpectedWorld(quadratic, time);
            // Original vertices are the origin, unit X and unit Y, and their sole inverse bind is identity.
            AssertPoint(expected.Translation, positions[0]);
            AssertPoint(expected.Translation + new Vector3(expected.M11, expected.M12, expected.M13), positions[1]);
            AssertPoint(expected.Translation + new Vector3(expected.M21, expected.M22, expected.M23), positions[2]);
            if (time.Equals(0f) && initial is not null)
                for (var vertex = 0; vertex < positions.Length; vertex++) AssertPoint(initial[vertex], positions[vertex]);
            initial ??= positions.ToArray();
        }
    }

    /// <summary>Checks original root controls and absence semantics without sampling another implementation.</summary>
    /// <param name="source">The retained controller bound to Bone_00.</param>
    private static void AssertRootSource(SceneGranny2SrtCurve source)
    {
        Assert.Equal(SceneGranny2TransformComponents.Translation | SceneGranny2TransformComponents.Rotation, source.Components);
        Assert.Equal(RootRest(), source.BindFrame.ScaleShear);
        Assert.Empty(source.ScaleRows);
        var translation = Assert.IsType<SceneGrannyCurve>(source.Translation);
        var rotation = Assert.IsType<SceneGrannyCurve>(source.Rotation);
        Assert.Equal(1, translation.Degree);
        Assert.Equal(1, rotation.Degree);
        Assert.Equal(new[] { 0f, 2 }, translation.Times);
        Assert.Equal(new[] { 0f, 2 }, rotation.Times);
        Assert.Equal(new[] { 0f, 0, 0, 4, 0, 0 }, translation.ControlPoints);
        Assert.Equal(new[] { 0f, 0, 0, 1, 0, 0, MathF.Sqrt(.5f), MathF.Sqrt(.5f) }, rotation.ControlPoints);
    }

    /// <summary>Checks the original negative/duplicate knots and full off-diagonal source controls after exactly one transpose.</summary>
    /// <param name="source">The retained controller bound to Bone_28.</param>
    private static void AssertQuadraticSource(SceneGranny2SrtCurve source)
    {
        Assert.Equal(SceneGranny2TransformComponents.ScaleShear, source.Components);
        Assert.Equal(SceneGrannySrt.Identity, source.BindFrame);
        Assert.Null(source.Translation);
        Assert.Null(source.Rotation);
        Assert.Equal(3, source.ScaleRows.Count);
        foreach (var row in source.ScaleRows)
        {
            Assert.Equal(2, row.Degree);
            Assert.Equal(QuadraticKnots, row.Times);
            Assert.Equal(3f, row.CurveDurationSeconds);
        }
        Assert.Equal(new[] { 1f, 0, 0, 1.25f, .0625f, -.0625f, 1.5f, .125f, -.125f, 1.75f, .1875f, -.1875f }, source.ScaleRows[0].ControlPoints);
        Assert.Equal(new[] { 0f, 1, 0, .125f, .875f, .015625f, .25f, .75f, .03125f, .375f, .625f, .046875f }, source.ScaleRows[1].ControlPoints);
        Assert.Equal(new[] { 0f, 0, 1, -.03125f, .03125f, 1.125f, -.0625f, .0625f, 1.25f, -.09375f, .09375f, 1.375f }, source.ScaleRows[2].ControlPoints);
    }

    /// <summary>Returns the source's stored root shear, transposed from Granny columns into scene rows.</summary>
    private static Matrix4x4 RootRest() => new(1, 0, 0, 0, 2, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);

    /// <summary>Returns the literal root-rest product with outer M12=2 placement and the Z-up to Y-up presentation.</summary>
    private static Matrix4x4 RootRestWorld() => new(1, 0, -2, 0, 2, 0, -5, 0, 0, 1, 0, 0, 0, 0, 0, 1);

    /// <summary>Provides independently expanded values for this fixed fixture; it is not a general Granny sampler.</summary>
    /// <param name="time">One of the explicitly tested playback times.</param>
    /// <returns>The effective control ordinal: (t+1/2)^2 through 1/2, then 1+4(t-1/2)/5.</returns>
    private static float QuadraticOrdinal(float time) => time switch
    {
        0 => .25f,
        .125f => .390625f,
        .5f => 1,
        1.5f => 1.8f,
        2 => 2.2f,
        3 => 3,
        _ => throw new ArgumentOutOfRangeException(nameof(time))
    };

    /// <summary>Supplies fixture-specific root matrix coefficients including native quaternion residual amplitude.</summary>
    /// <param name="time">One of the explicitly tested root-motion times.</param>
    /// <returns>Rounded matrix coefficients derived from the authored identity-to-90-degree controls and qualified normalization contract.</returns>
    /// <remarks>These fixed decimal values are independent expectations, not values captured from the evaluated scene.
    /// The tolerance covers PC24 stores; exact SLERP or retention of bind shear changes the interior points materially.</remarks>
    private static (float Cosine, float Sine) RootRotation(float time) => time switch
    {
        0 => (1, 0),
        .125f => (.99595491f, .08985444f),
        .5f => (.92978830f, .36809471f),
        1.5f => (.36809470f, .92978830f),
        2 => (0, 1),
        _ => throw new ArgumentOutOfRangeException(nameof(time))
    };

    /// <summary>Expands one fixture local matrix without invoking a source sampler, decomposition or adapter.</summary>
    /// <param name="quadratic">Whether to use the child shear source.</param><param name="time">A fixed replay time.</param>
    /// <returns>The expected complete local matrix in scene row-vector convention.</returns>
    private static Matrix4x4 ExpectedLocal(bool quadratic, float time)
    {
        if (quadratic)
        {
            var k = QuadraticOrdinal(time);
            return new Matrix4x4(1 + k / 4, k / 16, -k / 16, 0,
                k / 8, 1 - k / 8, k / 64, 0, -k / 32, k / 32, 1 + k / 8, 0, 0, 0, 0, 1);
        }
        var (cosine, sine) = RootRotation(time);
        return new Matrix4x4(cosine, sine, 0, 0, -sine, cosine, 0, 0, 0, 0, 1, 0, 2 * time, 0, 0, 1);
    }

    /// <summary>Expands the complete child world transform using known fixture shear and presentation axes.</summary>
    /// <param name="quadratic">Whether child scale/shear or the sparse root is animated.</param><param name="time">A fixed replay time.</param>
    /// <returns>The expected world matrix, with no call to production transform or skin composition.</returns>
    private static Matrix4x4 ExpectedWorld(bool quadratic, float time)
    {
        if (quadratic)
        {
            var k = QuadraticOrdinal(time);
            return new Matrix4x4(1 + 3 * k / 8, -k / 16, -2 - 13 * k / 16, 0,
                2 - k / 8, k / 64, -5 + 3 * k / 8, 0, k / 32, 1 + k / 8, -3 * k / 32, 0, 0, 0, 0, 1);
        }
        var (cosine, sine) = RootRotation(time);
        return new Matrix4x4(cosine, 0, -2 * cosine - sine, 0, -sine, 0, 2 * sine - cosine, 0,
            0, 1, 0, 0, 2 * time, 0, -4 * time, 1);
    }

    /// <summary>Checks every matrix lane, including affine borders, with the fixture's composition tolerance.</summary>
    /// <param name="expected">The independently expanded matrix.</param><param name="actual">The native evaluated matrix.</param>
    private static void AssertMatrix(Matrix4x4 expected, Matrix4x4 actual)
    {
        for (var row = 0; row < 4; row++)
            for (var column = 0; column < 4; column++)
                Assert.InRange(MathF.Abs(expected[row, column] - actual[row, column]), 0, Tolerance);
    }

    /// <summary>Compares complete world positions without accepting nonfinite or accumulated deformation.</summary>
    /// <param name="expected">The authored fixture's expected point.</param><param name="actual">The current evaluated point.</param>
    private static void AssertPoint(Vector3 expected, Vector3 actual) =>
        Assert.InRange(Vector3.Distance(expected, actual), 0, Tolerance);
}
