using System.Buffers.Binary;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Tests.Core.Browsing;
using AweMultitool.Tests.Core.Formats.Images;
using Slfx77.Multitool.Media.Images;

namespace AweMultitool.Tests.Core.Formats.Canvas;

/// <summary>Checks preview-only admission before decoding while preserving original inputs and authored subresources.</summary>
public sealed class TexturePreviewAdmissionTests
{
    /// <summary>Valid dimension headers exceeding policy are refused before their deliberately undersized pixel bodies decode.</summary>
    /// <param name="dds">Uses a DDS declaration instead of a PNG with an independently repaired IHDR checksum.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OversizedHeadersRefuseBeforePixelDecode(bool dds)
    {
        var payload = dds ? CabinetThumbnailImages.Dds() : CabinetThumbnailImages.Png();
        if (dds)
        {
            BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(12), 4096);
            BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(16), 4096);
            BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(20), 16384);
        }
        else
        {
            BinaryPrimitives.WriteInt32BigEndian(payload.AsSpan(16), 4096);
            BinaryPrimitives.WriteInt32BigEndian(payload.AsSpan(20), 4096);
            BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(29), PngChecksum(payload.AsSpan(12, 17)));
        }
        using var input = Positioned(payload);

        Assert.Throws<NotSupportedException>(() => TexturePreviewPreparation.ReadLooseBounded(input,
            "misleading.sbg", 0, 0, new ImageFramePolicy(4, 4, 2, 128), 4096,
            TestContext.Current.CancellationToken));

        Assert.Equal(17, input.Position);
        Assert.True(input.CanRead);
        Assert.InRange(input.BytesRead, 1, 1024);
    }

    /// <summary>The original encoded extent is checked before reading either loose images or packed canvases.</summary>
    /// <param name="canvas">Selects the borrowed canvas route instead of the loose-image route.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EncodedLimitPrecedesHeaderReads(bool canvas)
    {
        using var input = new DdsReadProbeStream(new byte[21], declaredLength: 17 + 1024L * 1024 * 1024)
        { Position = 17 };
        var policy = new ImageFramePolicy(16, 16, 2, 256);
        var token = TestContext.Current.CancellationToken;

        Assert.Throws<NotSupportedException>(() => canvas
            ? TexturePreviewPreparation.ReadCanvasBounded(input, "canvas", policy, 512, token)
            : TexturePreviewPreparation.ReadLooseBounded(input, "image", 0, 0, policy, 512, token));

        Assert.Equal(0, input.BytesRead);
        Assert.Equal(17, input.Position);
        Assert.True(input.CanRead);
    }

    /// <summary>Canvas admission independently bounds dimensions and the raw scanline surface before unpacking missing rows.</summary>
    /// <param name="largeStride">A narrow image has excessive packed-surface allocation despite its small pixel area.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CanvasAdmissionBoundsPixelsAndRawSurface(bool largeStride)
    {
        using var fixture = new OmtThumbnailFixture();
        var payload = fixture.Payload.ToArray();
        BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(12), largeStride ? (short)1 : (short)4096);
        BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(14), largeStride ? (short)8192 : (short)4096);
        BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(20), largeStride ? short.MaxValue : (short)16384);
        using var input = Positioned(payload);
        var policy = largeStride
            ? new ImageFramePolicy(8192, 8192, 2, 256)
            : new ImageFramePolicy(4, 8192, 2, 256);

        Assert.Throws<NotSupportedException>(() => TexturePreviewPreparation.ReadCanvasBounded(
            input, "fixture", policy, 4096, TestContext.Current.CancellationToken));

        Assert.Equal(17, input.Position);
        Assert.True(input.CanRead);
        Assert.InRange(input.BytesRead, 1, 256);
    }

    /// <summary>Cancellation before or during header reads preserves the original token, borrowed cursor and ownership.</summary>
    /// <param name="canvas">Exercises packed canvas admission instead of ordinary image admission.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CancellationPreservesBorrowedInputAndToken(bool canvas)
    {
        using var fixture = new OmtThumbnailFixture();
        var payload = canvas ? fixture.Payload : CabinetThumbnailImages.Gif();
        var embedded = new byte[17 + payload.Length];
        payload.CopyTo(embedded, 17);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var input = new DdsReadProbeStream(embedded, maximumRead: 4,
            cancellation: cancellation, cancelAtPosition: 18)
        { Position = 17 };
        var policy = new ImageFramePolicy(16, 16, 2, 256);

        var error = Assert.ThrowsAny<OperationCanceledException>(() => canvas
            ? TexturePreviewPreparation.ReadCanvasBounded(input, "canvas", policy, 4096, cancellation.Token)
            : TexturePreviewPreparation.ReadLooseBounded(input, "image", 0, 0, policy, 4096, cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Equal(17, input.Position);
        Assert.True(input.CanRead);
        var bytesRead = input.BytesRead;
        var canceled = Assert.ThrowsAny<OperationCanceledException>(() => canvas
            ? TexturePreviewPreparation.ReadCanvasBounded(input, "canvas", policy, 4096, cancellation.Token)
            : TexturePreviewPreparation.ReadLooseBounded(input, "image", 0, 0, policy, 4096, cancellation.Token));
        Assert.Equal(cancellation.Token, canceled.CancellationToken);
        Assert.Equal(bytesRead, input.BytesRead);
        Assert.Equal(17, input.Position);
    }

    /// <summary>Bounded OMT previews read the retained source and actual header rather than a replacement path or stale catalog facts.</summary>
    [Fact]
    public void RetainedOmtSourceAndActualHeaderRemainAuthoritative()
    {
        var token = TestContext.Current.CancellationToken;
        using var fixture = new OmtThumbnailFixture(fileBacked: true);
        var expected = fixture.Source.Decode(fixture.Reference, token);
        File.Move(fixture.Source.Path, Path.Combine(fixture.Root, "original.omt"));
        File.WriteAllBytes(fixture.Source.Path, new byte[fixture.Container.Length]);
        using var replacement = File.Open(fixture.Source.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(OmCvDecoder.TryReadInfo(fixture.Payload, out var actualInfo));
        var reference = fixture.Reference with { Info = actualInfo with { Width = 1, Height = 1 } };
        using var unsupported = new TextureSourceCache();
        Assert.Throws<NotSupportedException>(() => TexturePreviewPreparation.ReadBounded(unsupported,
            reference, 0, 0, new ImageFramePolicy(6, 16, 2, 256), 4096, token));

        Assert.Throws<NotSupportedException>(() => TexturePreviewPreparation.ReadBounded(fixture.Source,
            reference, 0, 0, new ImageFramePolicy(5, 16, 2, 256), 4096, token));
        var result = TexturePreviewPreparation.ReadBounded(fixture.Source, reference, 0, 0,
            new ImageFramePolicy(6, 16, 2, 256), 4096, token);

        Assert.Equal((3, 2), (result.Image.Width, result.Image.Height));
        Assert.Equal(expected.Rgba, result.Image.Rgba);
        Assert.Null(result.Frames);
        Assert.Null(result.Mips);
        Assert.Equal(0, result.Level);
        Assert.Equal(0, result.FrameIndex);
    }

    /// <summary>Admitted first frames, later frames and authored mips retain their pixels without changing the legacy read route.</summary>
    [Fact]
    public void BoundedSelectionPreservesAuthoredPixelsAndFirstFrameFallback()
    {
        var token = TestContext.Current.CancellationToken;
        using var gif = Positioned(CabinetThumbnailImages.Gif());
        var first = TexturePreviewPreparation.ReadLooseBounded(gif, "missing.gif", 0, 0,
            new ImageFramePolicy(1, 1, 1, 1), 4096, token);
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, first.Image.Rgba);
        Assert.False(string.IsNullOrWhiteSpace(first.FrameDiagnostic));
        var later = TexturePreviewPreparation.ReadLooseBounded(gif, "missing.gif", 0, 1,
            new ImageFramePolicy(1, 1, 2, 16), 4096, token);
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, later.Image.Rgba);
        Assert.Equal(1, later.FrameIndex);
        Assert.Equal(17, gif.Position);
        using var dds = Positioned(AuthoredMipChain());
        var mip = TexturePreviewPreparation.ReadLooseBounded(dds, "missing.dds", 1, 0,
            new ImageFramePolicy(1, 1, 2, 16), 4096, token);
        Assert.Equal(new byte[] { 17, 34, 51, 128 }, mip.Image.Rgba);
        Assert.Equal((1, 1, 1), (mip.Image.Width, mip.Image.Height, mip.Level));
        Assert.Equal(17, dds.Position);
        Assert.Throws<NotSupportedException>(() => TexturePreviewPreparation.ReadLooseBounded(dds,
            "missing.dds", 0, 0, new ImageFramePolicy(1, 1, 2, 16), 4096, token));
        var legacy = TexturePreviewPreparation.ReadLoose(dds, "missing.dds", 0, 0, token);
        Assert.Equal((2, 2), (legacy.Image.Width, legacy.Image.Height));
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, legacy.Image.Rgba[..4]);
    }

    /// <summary>Places encoded input at a nonzero borrowed origin and reports partial-read consumption.</summary>
    /// <param name="payload">The independently authored encoded image.</param>
    /// <returns>A caller-owned cursor positioned at the image signature.</returns>
    private static DdsReadProbeStream Positioned(byte[] payload)
    {
        var embedded = new byte[17 + payload.Length];
        payload.CopyTo(embedded, 17);
        return new DdsReadProbeStream(embedded) { Position = 17 };
    }

    /// <summary>Calculates the standard PNG CRC directly so modified dimension metadata remains structurally valid.</summary>
    /// <param name="bytes">The IHDR type and data covered by its checksum.</param>
    /// <returns>The CRC value stored as a big-endian word.</returns>
    private static uint PngChecksum(ReadOnlySpan<byte> bytes)
    {
        var crc = uint.MaxValue;
        foreach (var value in bytes)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
                crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0u : 0xEDB88320u);
        }
        return ~crc;
    }

    /// <summary>Authors a red base and a distinct translucent one-pixel mip in an uncompressed DDS.</summary>
    /// <returns>A complete two-level DDS chain.</returns>
    private static byte[] AuthoredMipChain()
    {
        var bytes = new byte[148];
        CabinetThumbnailImages.Dds().AsSpan(0, 128).CopyTo(bytes);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), 0x2100F);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12), 2);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16), 2);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(20), 8);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(28), 2);
        for (var pixel = 0; pixel < 4; pixel++)
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(128 + pixel * 4), 0xFFFF0000);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(144), 0x80112233);
        return bytes;
    }
}
