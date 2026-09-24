using System.Buffers.Binary;
using System.Text;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Tests.Core.Operations;

namespace AweMultitool.Tests.Core.Formats.Level;

/// <summary>Checks one GAM parser across owned files, borrowed streams, malformed inputs and cancellation.</summary>
public sealed class GamStreamTests
{
    /// <summary>All seven kinds preserve Latin-1 bytes, extra raw bytes and wrapping checksums without borrowing source storage.</summary>
    /// <param name="wrongChecksum">Whether the authored checksum deliberately differs from the independently known sum.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryKindPreservesBytesAndChecksumStatus(bool wrongChecksum)
    {
        var bytes = AllKinds(wrongChecksum);
        var expected = GamFile.Parse(bytes, "fixture", TestContext.Current.CancellationToken);
        using var stream = new GamReadProbeStream(bytes, maximumRead: 3);
        var actual = GamFile.Parse(stream, bytes.Length, "fixture", TestContext.Current.CancellationToken);

        AssertEquivalent(expected, actual);
        Assert.Equal("LVé1", actual.LevelId);
        var entity = Assert.Single(actual.Objects);
        Assert.Equal("3PIC", entity.ClassCode);
        Assert.Equal(wrongChecksum ? 2u : 1u, entity.Checksum);
        Assert.Equal(!wrongChecksum, entity.IsChecksumValid);
        Assert.Equal(new[] { GamValueKind.None, GamValueKind.Text, GamValueKind.Flags, GamValueKind.Real,
            GamValueKind.Enumeration, GamValueKind.Reserved, GamValueKind.Word },
            entity.Properties.Take(7).Select(property => property.Kind));
        Assert.Equal("café", entity.Properties[1].Name);
        Assert.Equal("é\u0080", entity.Properties[1].Text);
        Assert.Equal(new byte[] { 0xe9, 0x80 }, entity.Properties[1].Raw);
        Assert.Equal(new byte[] { 255, 255, 255, 255, 0xa5 }, entity.Properties[2].Raw);
        Assert.Equal(1f, entity.Properties[3].Real);
        Assert.Empty(entity.Properties[0].Raw);
        Assert.Empty(entity.Properties[5].Raw);
        Assert.Equal(new byte[] { 9 }, entity.Properties[7].Raw);
        Assert.Equal(new byte[] { 1, 2 }, entity.Properties[8].Raw);
        Assert.Equal(bytes.Length, actual.BytesConsumed);
        Array.Fill(bytes, (byte)0);
        Assert.Equal(new byte[] { 0xe9, 0x80 }, entity.Properties[1].Raw);
        Assert.Equal("é\u0080", entity.Properties[1].Text);
        Assert.False(stream.IsDisposed);
    }

    /// <summary>A current-position nonseekable source supports bounded fragments without consuming trailing container bytes.</summary>
    /// <param name="maximumRead">The maximum physical read fragment.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    public void ShortReadsLeaveTrailingBytesAndBorrowedOwnerUntouched(int maximumRead)
    {
        var payload = AllKinds(extraRawBytes: 32769);
        byte[] containing = [0x11, 0x22, 0x33, .. payload, 0xd1, 0xd2, 0xd3];
        using var stream = new GamReadProbeStream(containing, origin: 3, maximumRead: maximumRead);

        var actual = GamFile.Parse(stream, payload.Length + 2L, "embedded", TestContext.Current.CancellationToken);

        AssertEquivalent(GamFile.Parse(payload, "embedded", TestContext.Current.CancellationToken), actual);
        Assert.Equal(payload.Length, actual.BytesConsumed);
        Assert.Equal(payload.Length, stream.BytesRead);
        Assert.InRange(stream.LargestReadRequest, 1, 16 * 1024);
        Assert.Equal(32769, actual.Objects[0].Properties[8].Raw.Length);
        Assert.Equal(0x7d, actual.Objects[0].Properties[8].Raw[^1]);
        Assert.False(stream.IsDisposed);
        Assert.Equal(0xd1, stream.ReadByte());
        Assert.Equal(0xd2, stream.ReadByte());
        Assert.Equal(0xd3, stream.ReadByte());
    }

    /// <summary>Truncation, corrupt type codes, text-size mismatches and impossible lengths fail on both entry points.</summary>
    [Fact]
    public void MalformedFieldsAndEveryTruncationRejectOnBothPaths()
    {
        var valid = AllKinds();
        var malformed = new List<byte[]>
        {
            CreateLevel([("field", 7u, 0u, [])]),
            CreateLevel([("field", 1u, 2u, new byte[] { 1, (byte)'x' })]),
            CreateLevel([("field", 6u, uint.MaxValue, [])]),
            CreateLevel([("field", 1u, 0u, Array.Empty<byte>())])
        };
        for (var length = 0; length < valid.Length; length++) malformed.Add(valid[..length]);
        foreach (var payload in malformed)
        {
            var expected = Assert.Throws<InvalidDataException>(() => GamFile.Parse(payload, "malformed",
                TestContext.Current.CancellationToken));
            using var stream = new GamReadProbeStream(payload, maximumRead: 2);
            var actual = Assert.Throws<InvalidDataException>(() => GamFile.Parse(stream, payload.Length,
                "malformed", TestContext.Current.CancellationToken));
            Assert.Equal(expected.Message, actual.Message);
            Assert.False(stream.IsDisposed);
            Assert.InRange(stream.BytesRead, 0, payload.Length);
        }

        using var limited = new GamReadProbeStream(valid, maximumRead: 2);
        Assert.Throws<InvalidDataException>(() => GamFile.Parse(limited, valid.Length - 1L,
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.InRange(limited.BytesRead, 0, valid.Length - 1);

        using var premature = new GamReadProbeStream(valid[..^1], maximumRead: 2);
        Assert.Throws<InvalidDataException>(() => GamFile.Parse(premature, valid.Length,
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(valid.Length - 1, premature.BytesRead);
        Assert.False(premature.IsDisposed);
    }

    /// <summary>Cancellation propagates its token before or during reads and never contaminates a later independent parse.</summary>
    /// <param name="beforeRead">Whether cancellation precedes admission instead of occurring in the object header.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CancellationRetiresNeitherBorrowedSourceNorFutureParses(bool beforeRead)
    {
        var bytes = AllKinds();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var stream = new GamReadProbeStream(bytes, maximumRead: 2, cancellation: cancellation, cancelAfterBytes: 12);
        if (beforeRead) cancellation.Cancel();

        var error = Assert.ThrowsAny<OperationCanceledException>(() => GamFile.Parse(stream, bytes.Length,
            "canceled", cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.False(stream.IsDisposed);
        if (beforeRead) Assert.Equal(0, stream.BytesRead);
        else Assert.InRange(stream.BytesRead, 1, bytes.Length - 1);
        Assert.ThrowsAny<OperationCanceledException>(() => GamFile.Parse(bytes, "canceled", cancellation.Token));
        using var retry = new GamReadProbeStream(bytes, maximumRead: 3);
        AssertEquivalent(GamFile.Parse(bytes, "level", TestContext.Current.CancellationToken), GamFile.Parse(retry, bytes.Length,
            cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>Extent and count limits refuse tiny hostile headers before payload reads or large declared allocations.</summary>
    [Fact]
    public void LimitsRejectDeclaredSizesAndCountsBeforePayloadReads()
    {
        using var empty = new GamReadProbeStream([]);
        Assert.Throws<ArgumentOutOfRangeException>(() => GamFile.Parse(empty, -1,
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.Throws<InvalidDataException>(() => GamFile.Parse(empty, GamFile.MaximumInputBytes + 1L,
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(0, empty.BytesRead);
        Assert.False(empty.IsDisposed);

        byte[] header = [.. "LEV1"u8, 0, 0, 0, 0];
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), checked((uint)GamFile.MaximumObjects + 1u));
        using var objects = new GamReadProbeStream(header);
        Assert.Throws<InvalidDataException>(() => GamFile.Parse(objects, GamFile.MaximumInputBytes,
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.InRange(objects.BytesRead, 0, 8);

        var propertiesHeader = CreateLevel([]);
        BinaryPrimitives.WriteUInt32BigEndian(propertiesHeader.AsSpan(12), 1025);
        using var properties = new GamReadProbeStream(propertiesHeader);
        Assert.Throws<InvalidDataException>(() => GamFile.Parse(properties, GamFile.MaximumInputBytes,
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.InRange(properties.BytesRead, 0, 16);
        Assert.False(properties.IsDisposed);
    }

    /// <summary>Owned file parsing releases its handle after success, malformed input or cancellation.</summary>
    /// <param name="outcome">Zero parses successfully, one supplies truncation and two cancels before parsing.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void FileParserReleasesOwnedHandleOnEveryExit(int outcome)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "fixture.gam");
        var payload = outcome == 1 ? AllKinds()[..^1] : AllKinds();
        File.WriteAllBytes(path, payload);
        if (outcome == 1) Assert.Throws<InvalidDataException>(() => GamFile.ParseFile(path, "malformed",
            TestContext.Current.CancellationToken));
        else if (outcome == 2) Assert.ThrowsAny<OperationCanceledException>(() =>
            GamFile.ParseFile(path, cancellationToken: new CancellationToken(canceled: true)));
        else AssertEquivalent(GamFile.Parse(payload, "level", TestContext.Current.CancellationToken), GamFile.ParseFile(path,
            cancellationToken: TestContext.Current.CancellationToken));

        using var exclusive = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(payload.Length, exclusive.Length);
    }

    /// <summary>Builds an all-kind record whose four checksum words independently sum to one after UInt32 wraparound.</summary>
    /// <param name="wrongChecksum">Whether the trailing checksum is intentionally wrong.</param>
    /// <param name="extraRawBytes">The optional reserved payload length used to check bounded read requests.</param>
    /// <returns>A tiny fixture, except for the deliberately bounded 32 KiB read-size case.</returns>
    private static byte[] AllKinds(bool wrongChecksum = false, int extraRawBytes = 0)
    {
        var extra = extraRawBytes == 0 ? new byte[] { 1, 2 } : Enumerable.Repeat((byte)0x7d, extraRawBytes).ToArray();
        return CreateLevel([
            ("none", 0u, 0u, []), ("café", 1u, 2u, new byte[] { 2, 0xe9, 0x80 }),
            ("flags", 2u, 5u, new byte[] { 255, 255, 255, 255, 0xa5 }),
            ("real", 3u, 4u, new byte[] { 0x3f, 0x80, 0, 0 }),
            ("enum", 4u, 4u, new byte[] { 0, 0, 0, 2 }), ("reserved", 5u, 0u, []),
            ("word", 6u, 4u, new byte[] { 0xc0, 0x80, 0, 0 }),
            ("none-extra", 0u, 1u, new byte[] { 9 }), ("reserved-extra", 5u, (uint)extra.Length, extra)
        ], wrongChecksum ? 2u : 1u);
    }

    /// <summary>Writes the documented wire structure without interpreting or correcting authored property payloads.</summary>
    /// <param name="properties">Name, kind, declared size and exact encoded payload for each property.</param>
    /// <param name="checksum">The explicit stored checksum, independent of fixture property values.</param>
    /// <returns>One big-endian GAM object with independently supplied field contents.</returns>
    private static byte[] CreateLevel(IEnumerable<(string Name, uint Kind, uint Size, byte[] Value)> properties,
        uint checksum = 0)
    {
        var entries = properties.ToArray();
        using var output = new MemoryStream();
        output.Write(Encoding.Latin1.GetBytes("LVé1"));
        WriteWord(output, 1);
        output.Write("3PIC"u8);
        WriteWord(output, (uint)entries.Length);
        foreach (var property in entries)
        {
            var name = Encoding.Latin1.GetBytes(property.Name);
            output.WriteByte(checked((byte)name.Length));
            output.Write(name);
            WriteWord(output, property.Kind);
            WriteWord(output, property.Size);
            output.Write(property.Value);
        }
        WriteWord(output, checksum);
        return output.ToArray();
    }

    /// <summary>Writes one independent big-endian fixture word.</summary>
    /// <param name="output">The owned fixture destination.</param>
    /// <param name="value">The exact UInt32 wire value.</param>
    private static void WriteWord(Stream output, uint value)
    {
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(word, value);
        output.Write(word);
    }

    /// <summary>Compares every exposed parsed field without relying on model reference equality.</summary>
    /// <param name="expected">The established span result.</param>
    /// <param name="actual">The stream or file result.</param>
    private static void AssertEquivalent(GamLevel expected, GamLevel actual)
    {
        Assert.Equal(expected.LevelId, actual.LevelId);
        Assert.Equal(expected.BytesConsumed, actual.BytesConsumed);
        Assert.Equal(expected.Objects.Count, actual.Objects.Count);
        for (var index = 0; index < expected.Objects.Count; index++)
        {
            var left = expected.Objects[index];
            var right = actual.Objects[index];
            Assert.Equal(left.ClassCode, right.ClassCode);
            Assert.Equal(left.Checksum, right.Checksum);
            Assert.Equal(left.IsChecksumValid, right.IsChecksumValid);
            Assert.Equal(left.Properties.Count, right.Properties.Count);
            for (var property = 0; property < left.Properties.Count; property++)
            {
                Assert.Equal(left.Properties[property].Name, right.Properties[property].Name);
                Assert.Equal(left.Properties[property].Kind, right.Properties[property].Kind);
                Assert.Equal(left.Properties[property].Text, right.Properties[property].Text);
                Assert.Equal(left.Properties[property].Raw, right.Properties[property].Raw);
            }
        }
    }
}
