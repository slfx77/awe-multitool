using System.Buffers.Binary;
using AweMultitool.Core.Formats.Granny;

namespace AweMultitool.Tests.Core.Formats.Granny;

public sealed class Gr2ModelBuilderTests
{
    [Fact]
    public void ScalarReaderAppliesGrannyNormalizationRules()
    {
        Span<byte> row = stackalloc byte[8];
        row[0] = 128;
        row[1] = unchecked((byte)-128);
        BinaryPrimitives.WriteUInt16LittleEndian(row[2..], 32_768);
        BinaryPrimitives.WriteUInt16LittleEndian(
            row[4..], BitConverter.HalfToUInt16Bits((Half)1.5f));

        Assert.Equal(128f / 255f,
            Gr2ModelBuilder.ReadScalar(row, Member(Gr2MemberType.NormalUInt8, 0, 1), 0));
        Assert.Equal(-1f,
            Gr2ModelBuilder.ReadScalar(row, Member(Gr2MemberType.BinormalInt8, 1, 1), 0));
        Assert.Equal(32_768f / 65_535f,
            Gr2ModelBuilder.ReadScalar(row, Member(Gr2MemberType.NormalUInt16, 2, 2), 0));
        Assert.Equal(1.5f,
            Gr2ModelBuilder.ReadScalar(row, Member(Gr2MemberType.Real16, 4, 2), 0));
    }

    [Fact]
    public void ScalarReaderRejectsAnElementOutsideItsRow()
    {
        var member = new Gr2TypeMember(
            default,
            Gr2MemberType.Real32,
            "Position",
            null,
            3,
            3,
            4,
            4,
            12,
            0,
            0,
            0,
            0);

        Assert.Throws<InvalidDataException>(() =>
            Gr2ModelBuilder.ReadScalar(new byte[8], member, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Gr2ModelBuilder.ReadScalar(new byte[16], member, 3));
    }

    private static Gr2TypeMember Member(Gr2MemberType type, int offset, int unitSize)
    {
        return new Gr2TypeMember(
            default,
            type,
            type.ToString(),
            null,
            0,
            1,
            offset,
            unitSize,
            unitSize,
            0,
            0,
            0,
            0);
    }
}