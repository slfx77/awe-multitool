using System.Buffers.Binary;
using AweMultitool.Core.Formats.Gen4;

namespace AweMultitool.Tests.Core.Formats.Gen4;

/// <summary>Checks bounded borrowed level reads against independently encoded objects and preserved byte-array behavior.</summary>
public sealed class LevelFileStreamTests
{
    /// <summary>Short reads retain each supported tail, property order, Windows-1252 slot and exact decoded raster.</summary>
    [Fact]
    public void MixedObjectsMatchArrayParsingAndIndependentMetadata()
    {
        var bytes = Gen4StreamFixture.MixedLevel();
        var expected = LevelFile.Parse(bytes, "mixed");
        using var source = new ObservedStream(bytes);

        var actual = LevelFile.Parse(source, "mixed", TestContext.Current.CancellationToken);

        AssertEquivalent(expected, actual);
        Assert.Equal([-1.5f, -.5f, .5f, 1.5f, 2.5f, 3.5f, 4.5f, 5.5f], actual.Parameters);
        Assert.Equal(["SPRT", "PART", "D3AI"], actual.Objects.Select(static item => item.Code));
        Assert.Equal([40, 712, 1015], actual.Objects.Select(static item => item.Offset));
        Assert.Equal([240, 0, 892], actual.Objects.Select(static item => item.TailLength));
        Assert.Equal([0, 0, 2], actual.Objects.Select(static item => item.AnimCount));
        var sprite = actual.Objects[0];
        Assert.Equal("CGAMEOBJECT_C2DSPRITE_DERIVED", sprite.ClassName);
        Assert.Equal("café", sprite.Name);
        Assert.Equal([new Gen4Property("Caption", "Café €"), new Gen4Property("caption", "‘q’")], sprite.Properties);
        Assert.Equal("‘q’", sprite.Value("CAPTION"));
        Assert.Equal(new Gen4Property(new string('K', 32), new string('V', 97)), Assert.Single(actual.Objects[1].Properties));
        Assert.Empty(actual.Objects[2].Properties);
        var grid = new byte[LevelDocument.WalkGridBytes];
        grid[0] = 1;
        grid[3 * 512 + 2] = 4;
        grid[^1] = 255;
        Assert.Equal(grid, actual.WalkGrid);
        Assert.True(actual.IsComplete);
        Assert.True(actual.HasWalkGrid);
        Assert.Equal(bytes.Length, actual.Length);
        Assert.Equal(bytes.Length, actual.BytesConsumed);
        AssertBorrowed(source);
        Assert.InRange(source.MaximumRequest, 1, 4096);
        Assert.InRange(source.BytesRead, LevelDocument.WalkGridBytes, bytes.Length);
    }

    /// <summary>The stream sniffer preserves strict minimum length, count bounds, class-prefix case and trailer heuristics.</summary>
    /// <param name="fault">The independently authored header or trailer variation.</param>
    /// <param name="admitted">Whether the original heuristic admits this candidate without requiring a complete parse.</param>
    [Theory]
    [InlineData("valid", true)]
    [InlineData("empty", false)]
    [InlineData("minimum", false)]
    [InlineData("zero-objects", false)]
    [InlineData("version", false)]
    [InlineData("zero-count", false)]
    [InlineData("maximum-count", true)]
    [InlineData("excess-count", false)]
    [InlineData("class-case", false)]
    [InlineData("unknown-class", true)]
    [InlineData("trailer", false)]
    public void SnifferMatchesExistingHeuristicAndRestoresOrigin(string fault, bool admitted)
    {
        var bytes = Gen4StreamFixture.MixedLevel();
        switch (fault)
        {
            case "empty": bytes = []; break;
            case "minimum":
                bytes = Gen4StreamFixture.Level();
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(36), 1);
                "CGAMEOBJECT"u8.CopyTo(bytes.AsSpan(44));
                break;
            case "zero-objects": bytes = Gen4StreamFixture.Level(); break;
            case "version": BinaryPrimitives.WriteUInt32LittleEndian(bytes, 261); break;
            case "zero-count": BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(36), 0); break;
            case "maximum-count": BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(36), 4096); break;
            case "excess-count": BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(36), 4097); break;
            case "class-case": bytes[44] = (byte)'c'; break;
            case "unknown-class": bytes = Gen4StreamFixture.Level(Gen4StreamFixture.Object("CGAMEOBJECT_UNSUPPORTED", 0)); break;
            case "trailer": bytes[Gen4StreamFixture.GridOffset - 1] = 0; break;
        }
        using var source = new ObservedStream(bytes);

        Assert.Equal(admitted, LevelFile.IsLevelFile(bytes));
        Assert.Equal(admitted, LevelFile.IsLevelFile(source, TestContext.Current.CancellationToken));

        AssertBorrowed(source);
        Assert.InRange(source.MaximumRequest, 0, 4096);
        Assert.InRange(source.BytesRead, 0, 512);
        if (fault == "zero-objects")
        {
            var document = LevelFile.Parse(source, "minimum", TestContext.Current.CancellationToken);
            AssertEquivalent(LevelFile.Parse(bytes, "minimum"), document);
            Assert.True(document.IsComplete);
            Assert.Empty(document.Objects);
            Assert.Equal(LevelDocument.WalkGridBytes, document.WalkGrid.Length);
            Assert.False(document.HasWalkGrid);
            AssertBorrowed(source);
        }
    }

    /// <summary>Unknown, incomplete and overflowing class tails retain only prior objects without claiming the walk grid.</summary>
    /// <param name="fault">The structural fault after the first independently encoded particle object.</param>
    /// <param name="retained">The expected number of completely traversed object records.</param>
    /// <param name="consumed">The exact offset where the old parser stops accounting for bytes.</param>
    [Theory]
    [InlineData("unknown", 1, 214)]
    [InlineData("properties", 1, 214)]
    [InlineData("animation-overflow", 1, 214)]
    [InlineData("animation-int-overflow", 1, 214)]
    [InlineData("animation-past-grid", 1, 214)]
    [InlineData("short-animation-count", 1, 262213)]
    [InlineData("short-sprite", 1, 262213)]
    [InlineData("short-prefix", 1, 262324)]
    [InlineData("truncated-grid", 2, 1015)]
    [InlineData("unmarked-trailer", 3, 2081)]
    [InlineData("trailing-byte", 3, 2081)]
    public void IncompleteTailsPreservePreviousObjectsAndExactConsumption(string fault, int retained, int consumed)
    {
        var bytes = IncompleteBytes(fault);
        var expected = LevelFile.Parse(bytes, "incomplete");
        using var source = new ObservedStream(bytes);

        var actual = LevelFile.Parse(source, "incomplete", TestContext.Current.CancellationToken);

        AssertEquivalent(expected, actual);
        Assert.Equal(retained, actual.Objects.Count);
        Assert.Equal(consumed, actual.BytesConsumed);
        Assert.False(actual.IsComplete);
        Assert.False(actual.HasWalkGrid);
        Assert.Empty(actual.WalkGrid);
        AssertBorrowed(source);
        Assert.InRange(source.MaximumRequest, 1, 4096);
    }

    /// <summary>Malformed headers and a source ending before its declared extent propagate failures and restore borrowed position.</summary>
    [Fact]
    public void InvalidHeadersAndPrematureEndLeaveTheSourceAvailable()
    {
        var badVersion = Gen4StreamFixture.MixedLevel();
        BinaryPrimitives.WriteUInt32LittleEndian(badVersion, 0);
        foreach (var bytes in new[] { new byte[39], badVersion })
        {
            using var source = new ObservedStream(bytes);
            var expectedFailure = Assert.Throws<InvalidDataException>(() => LevelFile.Parse(bytes, "invalid"));
            var actualFailure = Assert.Throws<InvalidDataException>(() => LevelFile.Parse(source, "invalid", TestContext.Current.CancellationToken));
            Assert.Equal("invalid: not a generation-4 level file.", expectedFailure.Message);
            Assert.Equal(expectedFailure.Message, actualFailure.Message);
            AssertBorrowed(source);
        }

        var complete = Gen4StreamFixture.MixedLevel();
        using var truncated = new ObservedStream(complete[..^1], extraLength: 1);
        Assert.Throws<EndOfStreamException>(() => LevelFile.Parse(truncated, "truncated", TestContext.Current.CancellationToken));
        AssertBorrowed(truncated);

        using var shortProbe = new ObservedStream(complete[..80], extraLength: complete.Length - 80);
        Assert.Throws<EndOfStreamException>(() => LevelFile.IsLevelFile(shortProbe, TestContext.Current.CancellationToken));
        AssertBorrowed(shortProbe);

        using var oversized = new ObservedStream(complete, extraLength: int.MaxValue);
        Assert.Throws<InvalidDataException>(() => LevelFile.Parse(oversized, "oversized", TestContext.Current.CancellationToken));
        Assert.False(LevelFile.IsLevelFile(oversized, TestContext.Current.CancellationToken));
        Assert.Equal(0, oversized.BytesRead);
        AssertBorrowed(oversized);
    }

    /// <summary>Cancellation during a partial header read or decoded grid read propagates promptly through both stream APIs.</summary>
    /// <param name="sniff">Whether to exercise the metadata-only sniffer.</param>
    /// <param name="cancelAfterBytes">The actual read-byte threshold that cancels the caller's token.</param>
    [Theory]
    [InlineData(false, 2)]
    [InlineData(false, 8192)]
    [InlineData(true, 2)]
    public void MidReadCancellationRestoresOriginAndNeverBecomesInvalidData(bool sniff, int cancelAfterBytes)
    {
        using var canceled = new CancellationTokenSource();
        using var source = new ObservedStream(Gen4StreamFixture.MixedLevel())
        {
            AfterRead = count => { if (count >= cancelAfterBytes) canceled.Cancel(); }
        };

        var failure = Assert.ThrowsAny<OperationCanceledException>(() =>
        {
            if (sniff) LevelFile.IsLevelFile(source, canceled.Token);
            else LevelFile.Parse(source, "cancel", canceled.Token);
        });

        Assert.Equal(canceled.Token, failure.CancellationToken);
        Assert.InRange(source.BytesRead, cancelAfterBytes, cancelAfterBytes + 2);
        Assert.InRange(source.MaximumRequest, 1, 4096);
        AssertBorrowed(source);
    }

    /// <summary>Pre-cancellation performs no reads, and unsupported source capabilities remain argument errors without ownership transfer.</summary>
    [Fact]
    public void PreconditionsAndPreCancellationDoNotTakeOwnership()
    {
        Assert.Throws<ArgumentNullException>(() => LevelFile.Parse((Stream)null!, "null", TestContext.Current.CancellationToken));
        Assert.Throws<ArgumentNullException>(() => LevelFile.IsLevelFile((Stream)null!, TestContext.Current.CancellationToken));
        var canceled = new CancellationToken(canceled: true);
        using var source = new ObservedStream(Gen4StreamFixture.MixedLevel());
        Assert.Equal(canceled, Assert.ThrowsAny<OperationCanceledException>(() => LevelFile.Parse(source, "cancel", canceled)).CancellationToken);
        Assert.Equal(canceled, Assert.ThrowsAny<OperationCanceledException>(() => LevelFile.IsLevelFile(source, canceled)).CancellationToken);
        Assert.Equal(0, source.BytesRead);
        AssertBorrowed(source);
        using var nonseekable = new ObservedStream(Gen4StreamFixture.MixedLevel()) { AllowSeek = false };
        using var unreadable = new ObservedStream(Gen4StreamFixture.MixedLevel()) { AllowRead = false };
        foreach (var invalid in new[] { nonseekable, unreadable })
        {
            Assert.Throws<ArgumentException>(() => LevelFile.Parse(invalid, "capability", TestContext.Current.CancellationToken));
            Assert.Throws<ArgumentException>(() => LevelFile.IsLevelFile(invalid, TestContext.Current.CancellationToken));
            Assert.Equal(Gen4StreamFixture.Origin, invalid.Position);
            Assert.Equal(0, invalid.BytesRead);
            Assert.False(invalid.WasDisposed);
        }
    }

    /// <summary>Builds faults whose exact stopping offsets are independent of either parser entry point.</summary>
    /// <param name="fault">The requested malformed class-tail or trailer case.</param>
    /// <returns>A payload that passes the minimum header-size gate but cannot be fully traversed.</returns>
    private static byte[] IncompleteBytes(string fault)
    {
        if (fault is "truncated-grid" or "unmarked-trailer" or "trailing-byte")
        {
            var mixed = Gen4StreamFixture.MixedLevel();
            if (fault == "truncated-grid") return mixed[..^1];
            if (fault == "trailing-byte") return [.. mixed, 0xff];
            mixed[Gen4StreamFixture.GridOffset - 1] = 0;
            return mixed;
        }
        if (fault is "short-animation-count" or "short-sprite" or "short-prefix")
        {
            var first = Gen4StreamFixture.Object("CGAMEOBJECT_C3DPARTICLES", 0,
                Enumerable.Repeat((Array.Empty<byte>(), Array.Empty<byte>()), 2031).ToArray());
            if (fault == "short-prefix")
                first = Gen4StreamFixture.Object("CGAMEOBJECT_C2DSPRITE", 240,
                    Enumerable.Repeat((Array.Empty<byte>(), Array.Empty<byte>()), 2030).ToArray());
            var second = Gen4StreamFixture.Object(fault == "short-sprite"
                ? "CGAMEOBJECT_C2DSPRITE" : "CGAMEOBJECT_C3DOBJECT", 0);
            var level = Gen4StreamFixture.Level(first, second);
            return level[..(40 + first.Length + (fault == "short-prefix" ? 10 : second.Length))];
        }
        var tail = Gen4StreamFixture.Object(fault == "unknown" ? "CGAMEOBJECT_UNSUPPORTED" : "CGAMEOBJECT_C3DOBJECT", 756);
        if (fault == "properties") BinaryPrimitives.WriteUInt16LittleEndian(tail.AsSpan(172), ushort.MaxValue);
        else BinaryPrimitives.WriteUInt32LittleEndian(tail.AsSpan(174 + 712), fault switch
        {
            "animation-overflow" => 0x4000_0000,
            "animation-int-overflow" => uint.MaxValue,
            "animation-past-grid" => 5000,
            _ => 0
        });
        return Gen4StreamFixture.Level(Gen4StreamFixture.Object("CGAMEOBJECT_C3DPARTICLES", 0), tail);
    }

    /// <summary>Compares all retained fields without relying on reference equality for document or object lists.</summary>
    /// <param name="expected">The preserved byte-array API result.</param>
    /// <param name="actual">The borrowed stream API result.</param>
    private static void AssertEquivalent(LevelDocument expected, LevelDocument actual)
    {
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.Version, actual.Version);
        Assert.Equal(expected.Parameters, actual.Parameters);
        Assert.Equal(expected.Length, actual.Length);
        Assert.Equal(expected.BytesConsumed, actual.BytesConsumed);
        Assert.Equal(expected.IsComplete, actual.IsComplete);
        Assert.Equal(expected.HasWalkGrid, actual.HasWalkGrid);
        Assert.Equal(expected.WalkGrid, actual.WalkGrid);
        Assert.Equal(expected.Objects.Count, actual.Objects.Count);
        for (var index = 0; index < expected.Objects.Count; index++)
        {
            var left = expected.Objects[index];
            var right = actual.Objects[index];
            Assert.Equal(left.Code, right.Code);
            Assert.Equal(left.ClassName, right.ClassName);
            Assert.Equal(left.Name, right.Name);
            Assert.Equal(left.Offset, right.Offset);
            Assert.Equal(left.TailLength, right.TailLength);
            Assert.Equal(left.AnimCount, right.AnimCount);
            Assert.Equal(left.Properties, right.Properties);
        }
    }

    /// <summary>Checks that a completed, failed or canceled operation leaves its borrowed source at its incoming position.</summary>
    /// <param name="source">The concrete instrumented stream supplied to the production parser.</param>
    private static void AssertBorrowed(ObservedStream source)
    {
        Assert.Equal(Gen4StreamFixture.Origin, source.Position);
        Assert.True(source.CanRead);
        Assert.True(source.CanSeek);
        Assert.False(source.WasDisposed);
    }

    /// <summary>Records requested ranges before returning three-byte partial reads or exposing an early physical end.</summary>
    private sealed class ObservedStream : MemoryStream
    {
        private readonly long _extraLength;
        private readonly byte[] _partial = new byte[3];

        /// <summary>Places the independently encoded level after a nonzero borrowed origin.</summary>
        /// <param name="bytes">The physical payload bytes.</param>
        /// <param name="extraLength">Additional declared extent used only to simulate source truncation.</param>
        internal ObservedStream(byte[] bytes, long extraLength = 0) : base(Gen4StreamFixture.Prefix(bytes))
        {
            _extraLength = extraLength;
            Position = Gen4StreamFixture.Origin;
        }

        /// <summary>The largest requested encoded range before the simulated short read.</summary>
        internal int MaximumRequest { get; private set; }
        /// <summary>The actual bytes delivered across all reads.</summary>
        internal int BytesRead { get; private set; }
        /// <summary>Whether any owner has disposed this stream.</summary>
        internal bool WasDisposed { get; private set; }
        /// <summary>Whether the stream advertises the parser's required seeking capability.</summary>
        internal bool AllowSeek { get; init; } = true;
        /// <summary>Whether the stream advertises the parser's required reading capability.</summary>
        internal bool AllowRead { get; init; } = true;
        /// <summary>The optional deterministic callback after a physical partial read.</summary>
        internal Action<int>? AfterRead { get; init; }
        /// <summary>The advertised readable state, including real disposal.</summary>
        public override bool CanRead => AllowRead && base.CanRead;
        /// <summary>The advertised seekable state, including real disposal.</summary>
        public override bool CanSeek => AllowSeek && base.CanSeek;
        /// <summary>The declared source extent, optionally longer than its physical backing bytes.</summary>
        public override long Length => base.Length + _extraLength;

        /// <summary>Measures the original request, limits the physical result and observes cancellation after returning bytes.</summary>
        /// <param name="buffer">The production parser's requested read destination.</param>
        /// <returns>At most three actual source bytes.</returns>
        public override int Read(Span<byte> buffer)
        {
            MaximumRequest = Math.Max(MaximumRequest, buffer.Length);
            var count = base.Read(_partial, 0, Math.Min(buffer.Length, _partial.Length));
            _partial.AsSpan(0, count).CopyTo(buffer);
            BytesRead += count;
            AfterRead?.Invoke(BytesRead);
            return count;
        }

        /// <summary>Routes array-based reads through the same bounded-read and cancellation instrumentation.</summary>
        /// <param name="buffer">The production destination buffer.</param>
        /// <param name="offset">Its initial writable index.</param>
        /// <param name="count">The untruncated requested byte count.</param>
        /// <returns>The observed partial-read byte count.</returns>
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        /// <summary>Records ownership transfer if the parser incorrectly disposes a borrowed source.</summary>
        /// <param name="disposing">Whether managed resources are being released.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing) WasDisposed = true;
            base.Dispose(disposing);
        }
    }
}
