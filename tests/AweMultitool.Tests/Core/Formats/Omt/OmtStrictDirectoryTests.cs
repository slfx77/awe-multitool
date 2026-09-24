// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Text;
using AweMultitool.Core.Formats.Omt;

namespace AweMultitool.Tests.Core.Formats.Omt;

/// <summary>Checks strict raw-directory retention, bounded malformed-input handling and borrowed source lifetime.</summary>
public sealed class OmtStrictDirectoryTests
{
    internal const int DirectoryOffset = 64;

    /// <summary>Raw source identities and the complete census remain distinct from legacy extraction names.</summary>
    [Fact]
    public void OriginalOccurrencesAndRawCensusSurviveLegacyNameDisambiguation()
    {
        var bytes = Container();
        var result = OmtFile.ReadStrict(bytes, TestContext.Current.CancellationToken);

        Assert.True(result.IsStrictSourceRead);
        Assert.Equal(2, result.Version);
        Assert.Equal(["same", "SAME", ""], result.SourceEntries.Select(entry => entry.Name));
        Assert.Equal([-17, -17, 42], result.SourceEntries.Select(entry => entry.Id));
        Assert.Equal(["3DSh", "3DSh", "Canv"], result.SourceEntries.Select(entry => entry.Type));
        Assert.Equal([0, 1, 2], result.SourceEntries.Select(entry => entry.Ordinal));
        Assert.Equal([0, 0, 1], result.SourceEntries.Select(entry => entry.TypeOrdinal));
        Assert.Equal([0, 1, 0], result.SourceEntries.Select(entry => entry.IndexWithinType));
        Assert.Equal([8, 12, 20], result.SourceEntries.Select(entry => entry.Offset));
        Assert.Equal([4, 4, 4], result.SourceEntries.Select(entry => entry.Length));
        Assert.Equal([76, 93, 118], result.SourceEntries.Select(entry => entry.RecordOffset));
        Assert.Equal([17, 17, 13], result.SourceEntries.Select(entry => entry.RecordLength));
        Assert.Equal(["same_-17", "SAME_-17", "Canv_42"], result.Entries.Select(entry => entry.Name));
        Assert.Equal(new OmtFreeBlock(16, 4), Assert.Single(result.FreeBlocks));
        Assert.Equal(bytes.Length, result.DirectoryEnd);

        Assert.Equal(10, result.SourceCensus.Count);
        Assert.Equal(Enumerable.Range(0, 10), result.SourceCensus.Select(record => record.Ordinal));
        var emptyType = Assert.Single(result.SourceCensus, record => record.Type == "mCTy");
        Assert.Equal(OmtDirectoryRecordKind.TypeHeader, emptyType.Kind);
        Assert.Equal(0, emptyType.DeclaredCount);
        Assert.Equal(1, emptyType.ParentOrdinal);
        Assert.Equal([0, 1, 2], result.SourceCensus.Where(record => record.Kind == OmtDirectoryRecordKind.Entry)
            .Select(record => record.EntryOrdinal!.Value));
        var next = DirectoryOffset;
        foreach (var record in result.SourceCensus.Skip(1))
        {
            Assert.Equal(next, record.Offset);
            next += record.Length;
        }
        Assert.Equal(bytes.Length, next);
        var legacy = OmtFile.Read(bytes);
        Assert.False(legacy.IsStrictSourceRead);
        Assert.Empty(legacy.SourceEntries);
        Assert.Empty(legacy.SourceCensus);
        Assert.Equal(result.Entries.Select(entry => entry.Name), legacy.Entries.Select(entry => entry.Name));
    }

    /// <summary>Partial metadata reads preserve a nonzero source origin and never access any chunk payload.</summary>
    [Fact]
    public void BorrowedStreamRetainsPositionAndReadsOnlyMetadata()
    {
        var bytes = Container();
        var expected = OmtFile.ReadStrict(bytes, TestContext.Current.CancellationToken);
        using var stream = new OmtStrictMetadataStream(bytes);

        var actual = OmtFile.ReadStrict(stream, TestContext.Current.CancellationToken);

        Assert.Equal(expected.SourceEntries, actual.SourceEntries);
        Assert.Equal(expected.SourceCensus, actual.SourceCensus);
        Assert.Equal(OmtStrictMetadataStream.Origin, stream.Position);
        Assert.True(stream.CanRead);
        Assert.InRange(stream.BytesRead, 1, bytes.Length);
    }

    /// <summary>High-bit counts, invalid pointers and overflowing declared extents fail without partial source metadata.</summary>
    /// <param name="offset">An independently known unsigned field offset in the fixture.</param>
    /// <param name="value">The invalid encoded value.</param>
    [Theory]
    [InlineData(4, -1)]
    [InlineData(4, 0)]
    [InlineData(64, -1)]
    [InlineData(72, -1)]
    [InlineData(80, -1)]
    [InlineData(84, -1)]
    [InlineData(84, int.MaxValue)]
    [InlineData(139, -1)]
    [InlineData(143, -1)]
    [InlineData(147, int.MaxValue)]
    public void MalformedCountsAndExtentsRestoreBorrowedPosition(int offset, int value)
    {
        var bytes = Container();
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(offset), value);
        using var stream = new OmtStrictMetadataStream(bytes);

        Assert.Throws<InvalidDataException>(() => OmtFile.ReadStrict(stream, TestContext.Current.CancellationToken));

        Assert.Equal(OmtStrictMetadataStream.Origin, stream.Position);
        Assert.True(stream.CanRead);
    }

    /// <summary>Revisions with different name or compression semantics are rejected before any directory interpretation.</summary>
    /// <param name="magic">The recognized but unadmitted container revision.</param>
    [Theory]
    [InlineData("0MFS")]
    [InlineData("0MF3")]
    public void OtherRevisionsAreExplicitlyUnsupported(string magic)
    {
        var bytes = Container();
        Encoding.ASCII.GetBytes(magic).CopyTo(bytes, 0);
        using var stream = new OmtStrictMetadataStream(bytes);

        Assert.Throws<NotSupportedException>(() => OmtFile.ReadStrict(stream, TestContext.Current.CancellationToken));

        Assert.Equal(OmtStrictMetadataStream.Origin, stream.Position);
        Assert.True(stream.CanRead);
    }

    /// <summary>Long-form Latin-1 text retains embedded zeros and its original encoded extent.</summary>
    [Fact]
    public void LongNameEncodingPreservesExactTextAndRecordSize()
    {
        const string name = "é\0 ";
        var bytes = Container(name, forceLongName: true);

        var result = OmtFile.ReadStrict(bytes, TestContext.Current.CancellationToken);

        Assert.Equal(name, result.SourceEntries[0].Name);
        Assert.Equal(12 + 6 + name.Length, result.SourceEntries[0].RecordLength);
        Assert.Equal(bytes.Length, result.DirectoryEnd);
    }

    /// <summary>Strict source accounting rejects released ranges or missing trailing records that legacy recovery can ignore.</summary>
    [Fact]
    public void StrictAccountingDoesNotChangeLegacyFreeBlockTolerance()
    {
        var stale = Container();
        BinaryPrimitives.WriteInt32BigEndian(stale.AsSpan(143), int.MaxValue);
        Assert.Empty(OmtFile.Read(stale).FreeBlocks);
        Assert.Throws<InvalidDataException>(() => OmtFile.ReadStrict(stale, TestContext.Current.CancellationToken));
        var missingCount = Container()[..139];
        Assert.Equal(139, OmtFile.Read(missingCount).DirectoryEnd);
        Assert.Throws<InvalidDataException>(() => OmtFile.ReadStrict(missingCount, TestContext.Current.CancellationToken));
        byte[] trailing = [.. Container(), 0];
        Assert.Equal(151, OmtFile.Read(trailing).DirectoryEnd);
        Assert.Throws<InvalidDataException>(() => OmtFile.ReadStrict(trailing, TestContext.Current.CancellationToken));
    }

    /// <summary>Declared names and census rows are bounded before their source metadata can grow without limit.</summary>
    [Fact]
    public void ExcessiveMetadataUsesExplicitBudgetFailures()
    {
        var longName = Container(new string('x', OmtFile.MaximumStrictNameCharacters + 1));
        Assert.Throws<NotSupportedException>(() => OmtFile.ReadStrict(longName, TestContext.Current.CancellationToken));
        var count = OmtFile.MaximumStrictDirectoryRecords;
        var manyTypes = new byte[DirectoryOffset + 4 + count * 8 + 4];
        "0MF2"u8.CopyTo(manyTypes);
        BinaryPrimitives.WriteInt32BigEndian(manyTypes.AsSpan(4), DirectoryOffset);
        BinaryPrimitives.WriteInt32BigEndian(manyTypes.AsSpan(DirectoryOffset), count);
        Assert.Throws<NotSupportedException>(() => OmtFile.ReadStrict(manyTypes, TestContext.Current.CancellationToken));
    }

    /// <summary>Cancellation preserves the exact caller token and source usability, including cancellation during a short read.</summary>
    [Fact]
    public void CancellationBeforeAndDuringMetadataReadsRetainsOwnership()
    {
        var bytes = Container();
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.Equal(canceled.Token, Assert.Throws<OperationCanceledException>(() =>
            OmtFile.ReadStrict(bytes, canceled.Token)).CancellationToken);
        using var during = new CancellationTokenSource();
        using var stream = new OmtStrictMetadataStream(bytes, during);

        var failure = Assert.Throws<OperationCanceledException>(() => OmtFile.ReadStrict(stream, during.Token));

        Assert.Equal(during.Token, failure.CancellationToken);
        Assert.Equal(OmtStrictMetadataStream.Origin, stream.Position);
        Assert.True(stream.CanRead);
        Assert.Equal(3, stream.BytesRead);
    }

    /// <summary>Builds independent raw metadata with repeated signed identities and an empty type group.</summary>
    private static byte[] Container(string firstName = "same", bool forceLongName = false)
    {
        using var stream = new MemoryStream();
        stream.Write("0MF2"u8);
        Word(stream, DirectoryOffset);
        stream.SetLength(DirectoryOffset);
        stream.Position = DirectoryOffset;
        Word(stream, 3);
        stream.Write("3DSh"u8);
        Word(stream, 2);
        Entry(stream, -17, 8, firstName, forceLongName);
        Entry(stream, -17, 12, "SAME");
        stream.Write("Canv"u8);
        Word(stream, 1);
        Entry(stream, 42, 20, "");
        stream.Write("mCTy"u8);
        Word(stream, 0);
        Word(stream, 1);
        Word(stream, 16);
        Word(stream, 4);
        return stream.ToArray();
    }

    /// <summary>Writes an independently framed directory occurrence, including explicit long-form names.</summary>
    private static void Entry(Stream stream, int id, int offset, string name, bool forceLong = false)
    {
        Word(stream, id);
        Word(stream, offset);
        Word(stream, 4);
        var text = Encoding.Latin1.GetBytes(name);
        if (forceLong || text.Length >= 255)
        {
            stream.WriteByte(255);
            stream.WriteByte(255);
            Word(stream, text.Length);
        }
        else stream.WriteByte((byte)text.Length);
        stream.Write(text);
    }

    /// <summary>Writes one original signed bit pattern as a big-endian directory word.</summary>
    private static void Word(Stream stream, int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        stream.Write(bytes);
    }
}
