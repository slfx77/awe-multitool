// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Images;
using AweMultitool.Tests.Core.Browsing;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Media.IO;

namespace AweMultitool.Tests.Core.Formats.Images;

/// <summary>Checks streamed loose texture preparation, observed identities and retained source ownership.</summary>
public sealed class LooseImageEncodingStreamTests
{
    /// <summary>File preparation preserves the established complete-buffer output and pixel-alpha interpretation.</summary>
    /// <param name="format">An ordinary bitmap, complete animation, or DDS with authored soft alpha.</param>
    [Theory]
    [InlineData("bmp")]
    [InlineData("gif")]
    [InlineData("dds")]
    public void StreamedEncodingMatchesCompleteBufferOutput(string format)
    {
        var payload = Payload(format);
        using var fixture = new LooseImageThumbnailFixture(payload);
        var token = TestContext.Current.CancellationToken;
        var expected = LooseImageFile.EncodeBytes(payload, Path.GetFileName(fixture.SourcePath), token);

        var actual = LooseImageFile.Encode(fixture.SourcePath, null, token);

        Assert.Equal(expected.Png, actual.Png);
        Assert.Equal((expected.Width, expected.Height, expected.HasTransparency, expected.HasSoftAlpha),
            (actual.Width, actual.Height, actual.HasTransparency, actual.HasSoftAlpha));
        using var readback = Image.Load<Rgba32>(actual.Png);
        if (format == "gif")
        {
            Assert.Equal(2, readback.Frames.Count);
            Assert.Equal(new Rgba32(255, 0, 0, 255), readback.Frames[0][0, 0]);
            Assert.Equal(new Rgba32(0, 0, 255, 255), readback.Frames[1][0, 0]);
        }
        if (format == "dds")
        {
            Assert.Equal((1, 1), (actual.Width, actual.Height));
            Assert.Equal(new Rgba32(17, 34, 51, 128), readback[0, 0]);
            Assert.True(actual.HasTransparency);
            Assert.True(actual.HasSoftAlpha);
        }
        AssertRetainedAndUnlocked(fixture.SourcePath, payload);
    }

    /// <summary>Observed non-PNG identities are stable, track consumed content and retire before completion.</summary>
    /// <param name="format">The decoder whose consumed bytes must determine its new transcript.</param>
    [Theory]
    [InlineData("bmp")]
    [InlineData("gif")]
    [InlineData("dds")]
    public void ObservedFingerprintTracksContentAndUsesItsDistinctSchema(string format)
    {
        var payload = format == "gif" ? CabinetThumbnailImages.Gif() : Payload(format);
        using var fixture = new LooseImageThumbnailFixture(payload);
        var first = EncodeFingerprint(fixture.SourcePath);
        var repeated = EncodeFingerprint(fixture.SourcePath);
        Assert.Equal(first, repeated);
        using (var legacy = new SourceReadFingerprint(TestContext.Current.CancellationToken))
        {
            legacy.Record(Path.GetFullPath(fixture.SourcePath), payload);
            Assert.NotEqual(Assert.IsType<byte[]>(legacy.Complete()), first);
        }

        // Change an actual pixel or palette channel without altering format, dimensions or source length.
        var changed = payload.ToArray();
        var offset = format switch { "bmp" => 56, "dds" => 128, _ => 13 };
        changed[offset] ^= 63;
        File.WriteAllBytes(fixture.SourcePath, changed);
        Assert.NotEqual(first, EncodeFingerprint(fixture.SourcePath));
        AssertRetainedAndUnlocked(fixture.SourcePath, changed);
    }

    /// <summary>The encoded source's unused trailing extent cannot cause an additional complete-file allocation.</summary>
    /// <param name="format">An ordinary ImageSharp source or the DDS streaming adapter.</param>
    /// <param name="fingerprint">Whether the decoder-read transcript is also captured.</param>
    [Theory]
    [InlineData("bmp", false)]
    [InlineData("bmp", true)]
    [InlineData("dds", false)]
    [InlineData("dds", true)]
    public void EncodedInputAllocationDoesNotGrowWithUnusedSourceExtent(string format, bool fingerprint)
    {
        var payload = Payload(format);
        using var fixture = new LooseImageThumbnailFixture(payload);
        var token = TestContext.Current.CancellationToken;
        var expected = LooseImageFile.Encode(fixture.SourcePath, null, token);
        const long expandedLength = 32L * 1024 * 1024;
        using (var source = File.Open(fixture.SourcePath, FileMode.Open, FileAccess.Write, FileShare.None))
            source.SetLength(expandedLength);
        using var content = fingerprint ? new SourceReadFingerprint(token) : null;

        var before = GC.GetAllocatedBytesForCurrentThread();
        var actual = LooseImageFile.Encode(fixture.SourcePath, content, token);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(expected.Png, actual.Png);
        Assert.True(allocated < expandedLength / 4,
            $"Preparing tiny {format} pixels allocated {allocated:N0} bytes for a {expandedLength:N0}-byte source.");
        if (content is not null)
        {
            Assert.Equal(1, content.Count);
            Assert.IsType<byte[]>(content.Complete());
        }
        using var retained = File.Open(fixture.SourcePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(expandedLength, retained.Length);
    }

    /// <summary>A malformed later animation frame remains an error and cannot strand the opened source handle.</summary>
    [Fact]
    public void MalformedLaterFrameReleasesTheSourceAndObservation()
    {
        var payload = CabinetThumbnailImages.Gif();
        payload[39] = 0;
        using var fixture = new LooseImageThumbnailFixture(payload);
        using var content = new SourceReadFingerprint(TestContext.Current.CancellationToken);

        Assert.ThrowsAny<ImageFormatException>(() => LooseImageFile.Encode(
            fixture.SourcePath, content, TestContext.Current.CancellationToken));

        // Completion must not report an unclosed observer even when no encoded result was produced.
        content.Complete();
        AssertRetainedAndUnlocked(fixture.SourcePath, payload);
    }

    /// <summary>Authors independent color data and animation timing rather than taking format from the misleading filename.</summary>
    /// <param name="format">The actual source encoding.</param>
    /// <returns>A complete encoded fixture with deterministic pixels and optional frame metadata.</returns>
    private static byte[] Payload(string format)
    {
        if (format == "bmp") return CabinetThumbnailImages.Bmp();
        if (format == "dds") return CabinetThumbnailImages.Dds();
        using var image = Image.Load<Rgba32>(CabinetThumbnailImages.Gif());
        image.Metadata.GetGifMetadata().RepeatCount = 3;
        image.Frames[0].Metadata.GetGifMetadata().FrameDelay = 7;
        image.Frames[1].Metadata.GetGifMetadata().FrameDelay = 13;
        using var output = new MemoryStream();
        image.SaveAsGif(output);
        return output.ToArray();
    }

    /// <summary>Completes one production read transcript only after the encoder relinquishes its observation.</summary>
    /// <param name="path">The original file whose identity remains constant across calls.</param>
    /// <returns>The completed observed-read digest.</returns>
    private static byte[] EncodeFingerprint(string path)
    {
        using var content = new SourceReadFingerprint(TestContext.Current.CancellationToken);
        LooseImageFile.Encode(path, content, TestContext.Current.CancellationToken);
        Assert.Equal(1, content.Count);
        return Assert.IsType<byte[]>(content.Complete());
    }

    /// <summary>Checks exact source preservation and exclusive reopen after success or decoding failure.</summary>
    /// <param name="path">The fixture-owned source.</param>
    /// <param name="expected">Its complete original contents.</param>
    private static void AssertRetainedAndUnlocked(string path, byte[] expected)
    {
        using var retained = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(expected.LongLength, retained.Length);
        var actual = new byte[expected.Length];
        retained.ReadExactly(actual);
        Assert.Equal(expected, actual);
    }
}
