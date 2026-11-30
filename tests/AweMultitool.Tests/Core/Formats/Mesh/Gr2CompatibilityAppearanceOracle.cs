// SPDX-License-Identifier: 0BSD
using System.Numerics;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks the retained browser projection against independent facts from the authored triangle fixtures.</summary>
/// <remarks>The browser intentionally replaces the fixture's nondecomposable bind and placement shear with
/// diagonal identity matrices and matching inverse binds. It retains ordinary quaternion SLERP and the
/// compatibility quadratic virtual-terminal convention. These expectations do not describe native source
/// playback or native file exports, and never invoke a builder, adapter or production sampler.</remarks>
internal static class Gr2CompatibilityAppearanceOracle
{
    private static readonly float[] RootTimes = [0, .125f, .5f, 1.5f, 2, 0];
    private static readonly float[] QuadraticTimes = [0, .125f, .5f, 1.5f, 2, 3, .5f, 0];

    /// <summary>Returns the original unit triangle after diagonal projection and Z-up to Y-up presentation.</summary>
    /// <param name="multipleModels">Whether to include the second independent model, translated five units along X.</param>
    /// <returns>Owned literal point arrays for either the rigid or skinned compatibility fixture.</returns>
    internal static Vector3[][] ExpectedRestPositions(bool multipleModels)
    {
        Vector3[] first = [Vector3.Zero, Vector3.UnitX, -Vector3.UnitZ];
        return multipleModels
            ? [first, [new(5, 0, 0), new(6, 0, 0), new(5, 0, -1)]]
            : [first];
    }

    /// <summary>Checks projected browser geometry through fixed forward and backward seeks, including both clip endpoints.</summary>
    /// <param name="scene">The reopened browser GLB; it supplies actual values only.</param>
    /// <param name="quadratic">Whether the fixture animates child shear instead of root translation and rotation.</param>
    /// <remarks>The evaluator is used only for actual output. Expected values come from the independent
    /// expressions below. Returning to zero also detects accumulated deformation.</remarks>
    internal static void AssertReplay(ModelDocument scene, bool quadratic)
    {
        var clip = Assert.Single(scene.Animations);
        Assert.Equal(quadratic ? 3f : 2f, clip.DurationSeconds);
        var token = TestContext.Current.CancellationToken;
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
        Assert.Single(pose.Instances);
        Vector3[]? initial = null;
        foreach (var time in quadratic ? QuadraticTimes : RootTimes)
        {
            evaluator.EvaluateClip(pose, 0, time, token);
            var actual = pose.GetWorldPositions(0).Span;
            var expected = ExpectedPositions(quadratic, time);
            Assert.Equal(3, actual.Length);
            for (var vertex = 0; vertex < actual.Length; vertex++)
            {
                AssertPoint(expected[vertex], actual[vertex]);
                if (time.Equals(0f) && initial is not null) AssertPoint(initial[vertex], actual[vertex]);
            }
            initial ??= actual.ToArray();
        }
    }

    /// <summary>Expands the projected fixture's three positions without evaluating a production curve or transform.</summary>
    /// <param name="quadratic">Whether the unchanged, untransposed matrix controls animate the child.</param>
    /// <param name="time">One of the fixed clip-local replay times.</param>
    /// <returns>The expected origin, unit-X and unit-Y positions after browser projection and presentation.</returns>
    /// <remarks>Root endpoints are identity and a positive 90-degree Z rotation over two seconds, so ordinary
    /// SLERP gives angle pi*t/4 and translation (2t,0,0). Quadratic controls remain untransposed in this
    /// compatibility path; its projected parent, placement and inverse binds are identity.</remarks>
    private static Vector3[] ExpectedPositions(bool quadratic, float time)
    {
        if (quadratic)
        {
            var ordinal = QuadraticOrdinal(time);
            return [Vector3.Zero,
                new(1 + ordinal / 4, -ordinal / 32, -ordinal / 8),
                new(ordinal / 16, ordinal / 32, -1 + ordinal / 8)];
        }
        var angle = MathF.PI * time / 4;
        var cosine = MathF.Cos(angle);
        var sine = MathF.Sin(angle);
        return [new(2 * time, 0, 0), new(2 * time + cosine, 0, -sine),
            new(2 * time - sine, 0, -cosine)];
    }

    /// <summary>Returns the independently expanded effective control ordinal for the fixed quadratic source.</summary>
    /// <param name="time">One of the explicitly tested times in the three-second clip.</param>
    /// <returns>The effective ordinal for knots [-.5,.5,.5,3] and terminal duration three.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The time is outside this oracle's enumerated samples.</exception>
    /// <remarks>Before .5, k=(t+.5)^2. Thereafter, with s=t-.5, k=1+.8s+.04s^2.
    /// The final virtual knot is -.5+3=2.5; its deliberate compatibility convention gives k=3.25
    /// at the endpoint, rather than the native stored-knot result k=3.</remarks>
    private static float QuadraticOrdinal(float time) => time switch
    {
        0 => .25f,
        .125f => .390625f,
        .5f => 1,
        1.5f => 1.84f,
        2 => 2.29f,
        3 => 3.25f,
        _ => throw new ArgumentOutOfRangeException(nameof(time))
    };

    /// <summary>Compares a complete position with a fixed tolerance for Float32 encoding and presentation rotation.</summary>
    /// <param name="expected">The independently derived fixture point.</param><param name="actual">The exported evaluated point.</param>
    private static void AssertPoint(Vector3 expected, Vector3 actual) =>
        Assert.InRange(Vector3.Distance(expected, actual), 0, .0001f);
}
