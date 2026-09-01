using System.Buffers.Binary;
using AweMultitool.Core.Formats.Granny;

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

        Assert.True(curve.TryEvaluate(0f, output, cycle: true, duration: 4f));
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
            (float.NegativeInfinity, "-Infinity"),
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
                CurveObject(0, [], [], controlsName: "Controlz"),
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

    [Fact]
    public void MatrixBindingCapabilityErrorRetainsTheAnimationComponentSource()
    {
        var curve = ReadCurve(
            2,
            [0f],
            [1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f],
            9,
            ScaleShearSemanticPath,
            "source-animation.gr2");
        var clip = new Gr2AnimationClip(
            "source-animation.gr2: clip[2] 'Idle' at section 0, offset 0x100",
            "Idle",
            1f,
            1f / 30f,
            []);

        var error = Assert.Throws<InvalidDataException>(() =>
            Gr2ModelBuilder.BuildMatrixTrack(clip, curve, node: 7));

        Assert.StartsWith(
            $"source-animation.gr2: {ScaleShearSemanticPath}",
            error.Message,
            StringComparison.Ordinal);
        Assert.Contains("non-empty degree-2 scale/shear curve", error.Message);
    }

    private static Gr2AnimationCurve ReadCurve(
        int degree,
        float[] knots,
        float[] controls,
        int dimension,
        string? semanticPath = null,
        string sourceName = "curve.gr2") =>
        Gr2AnimationCurve.Read(
            CurveObject(degree, knots, controls, sourceName: sourceName),
            dimension,
            semanticPath);

    private static Gr2Object CurveObject(
        int degree,
        float[] knots,
        float[] controls,
        string controlsName = "Controls",
        Gr2MemberType arrayElementType = Gr2MemberType.Real32,
        bool relocateControls = true,
        bool relocateKnots = true,
        string sourceName = "curve.gr2")
    {
        const int curveType = 0;
        const int scalarType = 128;
        const int rootObject = 256;
        const int knotData = 320;
        const int controlData = 512;
        var data = new byte[1024];
        var relocations = new List<Gr2Relocation>();
        var nextString = 192;

        WriteMember(0, Gr2MemberType.Int32, "Degree");
        WriteMember(32, Gr2MemberType.ReferenceToArray, "Knots", scalarType);
        WriteMember(64, Gr2MemberType.ReferenceToArray, controlsName, scalarType);
        WriteMemberRecord(data, 96, Gr2MemberType.End);

        WriteMember(128, arrayElementType, "Real32");
        WriteMemberRecord(data, 160, Gr2MemberType.End);

        Write(data, rootObject, unchecked((uint)degree));
        Write(data, rootObject + 4, (uint)knots.Length);
        if (knots.Length > 0 && relocateKnots)
        {
            Relocate(rootObject + 8, knotData);
        }

        Write(data, rootObject + 12, (uint)controls.Length);
        if (controls.Length > 0 && relocateControls)
        {
            Relocate(rootObject + 16, controlData);
        }

        for (var index = 0; index < knots.Length; index++)
        {
            WriteSingle(data, knotData + (index * sizeof(float)), knots[index]);
        }

        for (var index = 0; index < controls.Length; index++)
        {
            WriteSingle(data, controlData + (index * sizeof(float)), controls[index]);
        }

        var container = new Gr2Container
        {
            Name = sourceName,
            HeaderSize = 0,
            HeaderFormat = 0,
            Version = 6,
            TotalSize = data.Length,
            Crc = 0,
            SectionArrayOffset = 0,
            RootTypeDefinition = new Gr2Address(0, curveType),
            RootObject = new Gr2Address(0, rootObject),
            TypeTag = 0x8000000b,
            ExtraTags = [0u, 0u, 0u, 0u],
            Sections =
            [
                new Gr2Section
                {
                    Index = 0,
                    Compression = Gr2Compression.None,
                    DataOffset = 0,
                    DataSize = data.Length,
                    ExpandedDataSize = data.Length,
                    Alignment = 4,
                    First16Bit = data.Length,
                    First8Bit = data.Length,
                    RelocationsOffset = 0,
                    Relocations = relocations,
                    MarshallingOffset = 0,
                    Marshalling = [],
                    Data = data,
                },
            ],
        };
        return Gr2TypeTree.Parse(container).RootObject;

        void WriteMember(
            int offset, Gr2MemberType type, string name, int? referenceType = null)
        {
            WriteMemberRecord(data, offset, type);
            var nameOffset = nextString;
            nextString += WriteAscii(data, nextString, name);
            Relocate(offset + 4, nameOffset);
            if (referenceType is { } target)
            {
                Relocate(offset + 8, target);
            }
        }

        void Relocate(int source, int target)
        {
            Write(data, source, 0xbaadf00d);
            relocations.Add(new Gr2Relocation(source, new Gr2Address(0, target)));
        }
    }

    private static void WriteMemberRecord(
        byte[] data, int offset, Gr2MemberType type, int arrayWidth = 0)
    {
        Write(data, offset, (uint)type);
        Write(data, offset + 12, (uint)arrayWidth);
    }

    private static int WriteAscii(byte[] data, int offset, string text)
    {
        for (var index = 0; index < text.Length; index++)
        {
            data[offset + index] = checked((byte)text[index]);
        }

        data[offset + text.Length] = 0;
        return text.Length + 1;
    }

    private static void WriteSingle(byte[] data, int offset, float value) =>
        Write(data, offset, BitConverter.SingleToUInt32Bits(value));

    private static void Write(byte[] data, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset), value);
}
