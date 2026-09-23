using AweMultitool.Core.Formats.Granny;
using static AweMultitool.Tests.Core.Formats.Granny.Gr2AnimationCurveFixture;

namespace AweMultitool.Tests.Core.Formats.Granny;

public sealed class Gr2AnimationCurveTests
{
    private const string SemanticPath =
        "clip[2] 'Idle'/group[1] 'Bip01'/track[29] 'Bip01 R Calf'/PositionCurve";

    private const string ScaleShearSemanticPath =
        "clip[2] 'Idle'/group[1] 'Bip01'/track[29] 'Bip01 R Calf'/ScaleShearCurve";

    private static readonly float[] PreservedValues = [11f, 12f, 13f];
    private static readonly float[] FirstStepValues = [1f, 2f, 3f];
    private static readonly float[] SecondStepValues = [10f, 20f, 30f];
    private static readonly float[] LinearValues = [1f, 3f, 5f];
    private static readonly float[] CycledValues = [15f, 30f, 45f];
    private static readonly float[] QuadraticValues = [1f, 2f, 3f];
    private static readonly float[] LastQuadraticValues = [16f, 32f, 48f];

    [Fact]
    public void EmptyCurvePreservesTheBindComponent()
    {
        var curve = ReadCurve(2, [], [], 3);
        var output = new[] { 11f, 12f, 13f };

        Assert.Equal(2, curve.Degree);
        Assert.Equal(3, curve.Dimension);
        Assert.Equal(0, curve.KnotCount);
        Assert.True(curve.IsEmpty);
        Assert.False(curve.TryEvaluate(0.5f, output));
        Assert.Equal(PreservedValues, output);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(9)]
    public void ConstantCurveSupportsEveryTransformDimension(int dimension)
    {
        var controls = Enumerable.Range(1, dimension).Select(static value => (float)value).ToArray();
        var curve = ReadCurve(2, [0f], controls, dimension);
        var output = new float[dimension];

        Assert.False(curve.IsEmpty);
        Assert.True(curve.TryEvaluate(123f, output));
        Assert.Equal(controls, output);
    }

    [Fact]
    public void DegreeZeroSelectsTheFirstKnotStrictlyAfterTime()
    {
        var curve = ReadCurve(
            0,
            [0f, 1f],
            [1f, 2f, 3f, 10f, 20f, 30f],
            3);
        var output = new float[3];

        Assert.True(curve.TryEvaluate(-0.1f, output));
        Assert.Equal(FirstStepValues, output);
        Assert.True(curve.TryEvaluate(0f, output));
        Assert.Equal(SecondStepValues, output);
    }

    [Fact]
    public void DegreeOneInterpolatesAdjacentControls()
    {
        var curve = ReadCurve(
            1,
            [0f, 2f],
            [0f, 2f, 4f, 2f, 4f, 6f],
            3);
        var output = new float[3];

        Assert.True(curve.TryEvaluate(1f, output));
        Assert.Equal(LinearValues, output);
    }

    [Fact]
    public void DegreeOneCanInterpolateAcrossTheCycleBoundary()
    {
        var curve = ReadCurve(
            1,
            [1f, 3f],
            [10f, 20f, 30f, 20f, 40f, 60f],
            3);
        var output = new float[3];

        Assert.True(curve.TryEvaluate(0f, output, true, 4f));
        Assert.Equal(CycledValues, output);
    }

    [Fact]
    public void DegreeTwoEvaluatesSplineControlsRatherThanLinearKeys()
    {
        var curve = ReadCurve(
            2,
            [0f, 1f, 2f],
            [0f, 0f, 0f, 8f, 16f, 24f, 16f, 32f, 48f],
            3);
        var output = new float[3];

        Assert.True(curve.TryEvaluate(0.5f, output));
        Assert.Equal(QuadraticValues, output);

        Assert.True(curve.TryEvaluate(2f, output));
        Assert.Equal(LastQuadraticValues, output);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(10)]
    public void ReaderRejectsNonTransformDimensions(int dimension)
    {
        var value = CurveObject(0, [], []);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Gr2AnimationCurve.Read(value, dimension));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    public void ReaderRejectsUnsupportedDegrees(int degree)
    {
        var error = Assert.Throws<InvalidDataException>(() =>
            ReadCurve(degree, [0f], [1f, 2f, 3f], 3));

        Assert.Contains("unsupported degree", error.Message);
    }

    [Fact]
    public void ReaderRejectsMismatchedControlDimensions()
    {
        var error = Assert.Throws<InvalidDataException>(() =>
            ReadCurve(1, [0f, 1f], [1f, 2f, 3f], 3));

        Assert.Contains("2 knots and 3 controls for dimension 3", error.Message);
    }

    [Fact]
    public void ReaderRejectsNonFiniteAndDescendingValues()
    {
        var error = Assert.Throws<InvalidDataException>(() =>
            ReadCurve(1, [0f, float.NaN], new float[6], 3));
        Assert.Contains("non-finite knot", error.Message);
        Assert.Contains("(NaN)", error.Message);

        error = Assert.Throws<InvalidDataException>(() =>
            ReadCurve(1, [1f, 0f], new float[6], 3));
        Assert.Contains("descending knots", error.Message);

        error = Assert.Throws<InvalidDataException>(() =>
            ReadCurve(1, [0f], [1f, float.PositiveInfinity, 3f], 3));
        Assert.Contains("non-finite control", error.Message);
        Assert.Contains("(+Infinity)", error.Message);
    }

    [Fact]
    public void ReaderReportsSemanticPathAndDistinguishesNonFiniteControlKinds()
    {
        var cases = new (float Value, string Kind)[]
        {
            (float.NaN, "NaN"),
            (float.PositiveInfinity, "+Infinity"),
            (float.NegativeInfinity, "-Infinity")
        };

        foreach (var (value, kind) in cases)
        {
            var error = Assert.Throws<InvalidDataException>(() =>
                ReadCurve(1, [0f], [value, 2f, 3f], 3, SemanticPath));

            Assert.Contains(SemanticPath, error.Message);
            Assert.Contains($"non-finite control at index 0 ({kind})", error.Message);
        }
    }

    [Fact]
    public void ReaderRejectsWrongReflectedSchemas()
    {
        var error = Assert.Throws<InvalidDataException>(() =>
            Gr2AnimationCurve.Read(
                CurveObject(0, [], [], "Controlz"),
                3));
        Assert.Contains("exact Degree/Knots/Controls", error.Message);

        error = Assert.Throws<InvalidDataException>(() =>
            Gr2AnimationCurve.Read(
                CurveObject(
                    0,
                    [],
                    [],
                    arrayElementType: Gr2MemberType.Int32),
                3));
        Assert.Contains("not an array of scalar Real32", error.Message);
    }

    [Fact]
    public void ReaderRejectsNonEmptyArrayWithoutRelocatedData()
    {
        var error = Assert.Throws<InvalidDataException>(() =>
            Gr2AnimationCurve.Read(
                CurveObject(
                    0,
                    [0f],
                    [1f, 2f, 3f],
                    relocateKnots: false),
                3,
                SemanticPath));

        Assert.Contains($"{SemanticPath}.Knots", error.Message);
        Assert.Contains("has 1 elements but no data", error.Message);

        error = Assert.Throws<InvalidDataException>(() =>
            Gr2AnimationCurve.Read(
                CurveObject(
                    0,
                    [0f],
                    [1f, 2f, 3f],
                    relocateControls: false),
                3,
                SemanticPath));

        Assert.Contains($"{SemanticPath}.Controls", error.Message);
        Assert.Contains("has 3 elements but no data", error.Message);
    }

    [Fact]
    public void EvaluatorRejectsNonFiniteTimeAndShortDestinations()
    {
        var curve = ReadCurve(0, [0f], [1f, 2f, 3f], 3);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            curve.TryEvaluate(float.NaN, new float[3]));
        Assert.Throws<ArgumentException>(() => curve.TryEvaluate(0f, new float[2]));
    }

    /// <summary>An invalid matrix dimension retains the source component in its binding diagnostic.</summary>
    [Fact]
    public void InvalidMatrixBindingRetainsTheAnimationComponentSource()
    {
        var curve = ReadCurve(
            2,
            [0f],
            [1f, 0f, 0f],
            3,
            ScaleShearSemanticPath,
            "source-animation.gr2");
        var clip = new Gr2AnimationClip(
            "source-animation.gr2: clip[2] 'Idle' at section 0, offset 0x100",
            "Idle",
            1f,
            1f / 30f,
            []);

        var error = Assert.Throws<InvalidDataException>(() =>
            Gr2ModelBuilder.BuildMatrixTrack(clip, curve, 7));

        Assert.StartsWith(
            $"source-animation.gr2: {ScaleShearSemanticPath}",
            error.Message,
            StringComparison.Ordinal);
        Assert.Contains("invalid scale/shear matrix curve", error.Message);
    }

}
