// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Tests.Core.Formats.Audio;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.IO;

namespace AweMultitool.Tests.Core.Formats.Canvas;

/// <summary>Checks cancellable OmCv PNG encoding across borrowed leaves and retained source ownership.</summary>
public sealed class OmtTextureEncodingTests
{
    /// <summary>Owner refusal reaches the actual parsed header before any encoded pixel row is read or output is produced.</summary>
    [Fact]
    public void HeaderAdmissionPrecedesPixelRowsAndPreservesFailureIdentity()
    {
        using var fixture = new OmtThumbnailFixture();
        var expected = new IOException("Insufficient test capacity");
        var called = false;
        // The declared extent is complete, but only the 34-byte header is readable.
        // Any attempt to inspect an encoded pixel row before admission fails independently.
        using var source = new GuardedWaveMetadataStream(fixture.Payload.Length, (0, fixture.Payload[..34]));

        var actual = Assert.Throws<IOException>(() => OmtTextureSource.Encode(
            new BorrowedBinaryReader(source, TestContext.Current.CancellationToken), "face", info =>
            {
                called = true;
                Assert.Equal((3, 2, 32), (info.Width, info.Height, info.Depth));
                Assert.Equal(12, info.Omt!.RowBytes);
                throw expected;
            }));

        Assert.Same(expected, actual);
        Assert.True(called);
        Assert.InRange(source.Position, 0, 34);
        Assert.False(source.IsDisposed);
        // Admission is optional for existing callers, and the same untouched payload still renders exact pixels.
        AssertPixels(OmtTextureSource.Encode(fixture.Payload, "face", TestContext.Current.CancellationToken).Png, true);
    }

    /// <summary>Cancellation from the header callback is checked before pixel allocation with the original token.</summary>
    [Fact]
    public void HeaderAdmissionCancellationStopsBeforePixels()
    {
        using var fixture = new OmtThumbnailFixture();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var source = new GuardedWaveMetadataStream(fixture.Payload.Length, (0, fixture.Payload[..34]));
        var failure = Assert.ThrowsAny<OperationCanceledException>(() =>
            OmtTextureSource.Encode(new BorrowedBinaryReader(source, cancellation.Token), "face", _ => cancellation.Cancel()));

        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.InRange(source.Position, 0, 34);
        Assert.False(source.IsDisposed);
    }

    /// <summary>Palette counts are admitted without reading colors or allocating one object per declared entry.</summary>
    [Fact]
    public void HeaderAdmissionPrecedesLargePaletteMaterialization()
    {
        const int entries = 100_000;
        var header = new byte[41];
        "OmMC"u8.CopyTo(header);
        "OmGW"u8.CopyTo(header.AsSpan(8));
        BinaryPrimitives.WriteInt16BigEndian(header.AsSpan(12), 2);
        BinaryPrimitives.WriteInt16BigEndian(header.AsSpan(14), 1);
        BinaryPrimitives.WriteInt16BigEndian(header.AsSpan(16), 8);
        BinaryPrimitives.WriteInt16BigEndian(header.AsSpan(20), 2);
        BinaryPrimitives.WriteInt16BigEndian(header.AsSpan(30), 1);
        "OmPa"u8.CopyTo(header.AsSpan(32)); // Empty one-byte description precedes the count.
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(37), entries);
        const int bufferOffset = 41 + entries * 6;
        byte[] bufferLength = [0, 0, 0, 5];
        using var source = new GuardedWaveMetadataStream(bufferOffset + 9,
            (0, header), (bufferOffset, bufferLength));
        var expected = new IOException("Palette capacity unavailable");

        var observed = Assert.Throws<IOException>(() => OmtTextureSource.Encode(
            new BorrowedBinaryReader(source, TestContext.Current.CancellationToken), "palette", info =>
            {
                Assert.Equal((2, 1, 8), (info.Width, info.Height, info.Depth));
                Assert.Equal(new OmtCanvasInfo(2, 0, 1, "OmPa", entries), info.Omt);
                throw expected;
            }));

        Assert.Same(expected, observed);
        Assert.InRange(source.BytesRead, 1, 64);
        Assert.False(source.IsDisposed);

        // Admission does not impose the standalone converter's 256-entry palette limit.
        const int acceptedEntries = 257;
        var accepted = new byte[41 + acceptedEntries * 6 + 9];
        header.CopyTo(accepted, 0);
        BinaryPrimitives.WriteInt32BigEndian(accepted.AsSpan(37), acceptedEntries);
        accepted[41] = 255; // First RGB16 source entry expands to red.
        accepted[49] = 255; // Second entry expands to green.
        var acceptedBuffer = 41 + acceptedEntries * 6;
        bufferLength.CopyTo(accepted, acceptedBuffer);
        byte[] packedRow = [0, 3, 1, 0, 1]; // Byte-unit literal indices 0 and 1.
        packedRow.CopyTo(accepted, acceptedBuffer + 4);
        var encoded = OmtTextureSource.Encode(new BorrowedBinaryReader(accepted,
            TestContext.Current.CancellationToken), "palette", info => Assert.Equal(acceptedEntries, info.Omt!.PaletteEntries));
        using var decoded = Image.Load<Rgba32>(encoded.Png);
        Assert.Equal(new Rgba32(255, 0, 0, 255), decoded[0, 0]);
        Assert.Equal(new Rgba32(0, 255, 0, 255), decoded[1, 0]);
    }

    /// <summary>All encoding entry points retain exact pixels and distinguish used color keys from merely declared transparency.</summary>
    /// <param name="usesColorKey">Whether the declared color key matches the fixture's first pixel.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SpanStreamBorrowedReaderAndRetainedSourcePreserveBinaryAlpha(bool usesColorKey)
    {
        using var fixture = new OmtThumbnailFixture();
        var payload = fixture.Payload.ToArray();
        if (!usesColorKey) BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(24), 0x00ABC123);
        var originalPayload = payload.ToArray();
        var container = fixture.Container.ToArray();
        payload.CopyTo(container, fixture.Reference.Offset);
        File.WriteAllBytes(fixture.Source.Path, container);
        var token = TestContext.Current.CancellationToken;

        var fromSpan = OmtTextureSource.Encode(payload, "face", token);
        if (!usesColorKey)
        {
#pragma warning disable xUnit1051 // Deliberately verify the original public span overload remains compatible without a token.
            var legacy = OmtTextureSource.Encode(payload, "face");
#pragma warning restore xUnit1051
            Assert.Equal(fromSpan.Png, legacy.Png);
            Assert.Equal(fromSpan.HasTransparency, legacy.HasTransparency);
            Assert.Equal(fromSpan.HasSoftAlpha, legacy.HasSoftAlpha);
        }
        const int origin = 17;
        using var stream = new GuardedWaveMetadataStream((long)int.MaxValue + 4096, (origin, payload));
        stream.Position = origin;
        var fromStream = OmtTextureSource.Encode(stream, "face", token);
        Assert.Equal(origin, stream.Position);
        Assert.False(stream.IsDisposed);
        Assert.InRange(stream.BytesRead, 1, 1024);
        Assert.InRange(stream.LargestRead, 1, 64);

        var borrowed = new BorrowedBinaryReader(stream, token).Slice(0, payload.Length);
        var fromBorrowed = OmtTextureSource.Encode(borrowed, "face");
        Assert.False(stream.IsDisposed);
        // The internal reader borrows its cursor; restoration belongs to its enclosing source owner.
        stream.Position = origin;

        EncodedTexture fromRetained;
        var retained = OmtTextureSource.Open(fixture.Source.Path);
        using (retained)
        {
#pragma warning disable CA1859 // Exercise the retained source through the production texture interface.
            ITextureSource source = retained;
            fromRetained = source.Encode(fixture.Reference, token);
#pragma warning restore CA1859
        }
        Assert.Throws<ObjectDisposedException>(() => retained.Encode(fixture.Reference, token));

        foreach (var encoded in new[] { fromSpan, fromStream, fromBorrowed, fromRetained })
        {
            Assert.Equal((3, 2), (encoded.Width, encoded.Height));
            Assert.Equal(usesColorKey, encoded.HasTransparency);
            Assert.False(encoded.HasSoftAlpha);
            Assert.Equal(fromSpan.Png, encoded.Png);
            AssertPixels(encoded.Png, usesColorKey);
        }
        Assert.Equal(originalPayload, payload);
        AssertFileRetainedAndUnlocked(fixture.Source.Path, container);
    }

    /// <summary>A canceled span request rejects malformed bytes before parsing and preserves its exact operation token.</summary>
    [Fact]
    public void PreCanceledSpanDoesNotAttemptParsing()
    {
        byte[] malformed = [1, 2, 3];
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.Cancel();

        var failure = Assert.ThrowsAny<OperationCanceledException>(() =>
            OmtTextureSource.Encode(malformed, "malformed", cancellation.Token));

        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.Equal(new byte[] { 1, 2, 3 }, malformed);
    }

    /// <summary>Cancellation before reads or at the final encoded row restores the borrowed cursor and permits a later request.</summary>
    /// <param name="duringRead">Whether the last real encoded row read triggers cancellation synchronously.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CanceledStreamRetainsCallerOwnershipAndCanBeRetried(bool duringRead)
    {
        using var fixture = new OmtThumbnailFixture();
        const int origin = 17;
        using var stream = new GuardedWaveMetadataStream(origin + fixture.Payload.Length, (origin, fixture.Payload));
        stream.Position = origin;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        if (duringRead)
            stream.AfterRead = () =>
            {
                if (stream.Position == origin + fixture.Payload.Length) cancellation.Cancel();
            };
        else
            cancellation.Cancel();

        var failure = Assert.ThrowsAny<OperationCanceledException>(() =>
            OmtTextureSource.Encode(stream, "face", cancellation.Token));

        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.Equal(origin, stream.Position);
        Assert.False(stream.IsDisposed);
        if (duringRead) Assert.True(stream.BytesRead > 0);
        else Assert.Equal(0, stream.BytesRead);
        stream.AfterRead = null;
        var retried = OmtTextureSource.Encode(stream, "face", TestContext.Current.CancellationToken);
        AssertPixels(retried.Png, usesColorKey: true);
        Assert.Equal(origin, stream.Position);
        Assert.False(stream.IsDisposed);
    }

    /// <summary>A malformed canvas propagates its decoder error without closing or advancing the caller's stream.</summary>
    [Fact]
    public void MalformedStreamRestoresItsIncomingPosition()
    {
        using var fixture = new OmtThumbnailFixture();
        var malformed = fixture.Payload.ToArray();
        malformed[0] = 0;
        const int origin = 17;
        using var stream = new GuardedWaveMetadataStream(origin + malformed.Length, (origin, malformed));
        stream.Position = origin;

        Assert.Throws<InvalidDataException>(() =>
            OmtTextureSource.Encode(stream, "malformed", TestContext.Current.CancellationToken));

        Assert.Equal(origin, stream.Position);
        Assert.False(stream.IsDisposed);
        Assert.True(stream.BytesRead > 0);
    }

    /// <summary>Reads the real published PNG and compares its complete rows against independently authored RGBA values.</summary>
    /// <param name="png">The encoded output returned by the production encoder.</param>
    /// <param name="usesColorKey">Whether the magenta first pixel must be transparent.</param>
    private static void AssertPixels(byte[] png, bool usesColorKey)
    {
        using var image = Image.Load<Rgba32>(png);
        Assert.Equal((3, 2, 1), (image.Width, image.Height, image.Frames.Count));
        byte[] expected =
        [
            255, 0, 255, usesColorKey ? (byte)0 : (byte)255, 17, 34, 51, 255, 68, 85, 102, 255,
            119, 136, 153, 255, 170, 187, 204, 255, 221, 238, 255, 255
        ];
        var actual = new byte[expected.Length];
        image.CopyPixelDataTo(actual);
        Assert.Equal(expected, actual);
    }

    /// <summary>Verifies that retired retained-source encoding releases its handle without changing original container bytes.</summary>
    /// <param name="path">The exact fixture-owned container pathname.</param>
    /// <param name="expected">The complete small encoded container.</param>
    private static void AssertFileRetainedAndUnlocked(string path, byte[] expected)
    {
        using var source = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(expected.LongLength, source.Length);
        var actual = new byte[expected.Length];
        source.ReadExactly(actual);
        Assert.Equal(expected, actual);
    }
}
