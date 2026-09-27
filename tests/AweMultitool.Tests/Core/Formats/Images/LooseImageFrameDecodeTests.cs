// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Tests.Core.Browsing;
using SixLabors.ImageSharp;

namespace AweMultitool.Tests.Core.Formats.Images;

/// <summary>Checks first-frame decoding and cancellation through loose-image entry points and their texture adapters.</summary>
public sealed class LooseImageFrameDecodeTests
{
    /// <summary>A malformed later GIF frame cannot invalidate the independent first-frame pixels returned to any caller.</summary>
    /// <param name="route">The file, byte-buffer, interface, or mixed-source-cache entry point.</param>
    [Theory]
    [InlineData("path")]
    [InlineData("bytes")]
    [InlineData("source")]
    [InlineData("cache")]
    public void LaterAnimationFrameDoesNotAffectStaticPixels(string route)
    {
        var payload = CabinetThumbnailImages.Gif();
        payload[39] = 0;
        var borrowed = payload.ToArray();
        using var fixture = new LooseImageThumbnailFixture(payload);

        var image = Decode(route, fixture, borrowed, TestContext.Current.CancellationToken);

        Assert.Equal(payload, borrowed);
        Array.Fill(borrowed, (byte)0);
        Assert.Equal((1, 1, 32), (image.Width, image.Height, image.Depth));
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, image.Rgba);
        AssertFileRetainedAndUnlocked(fixture.SourcePath, payload);
    }

    /// <summary>Full-resolution decoding does not inherit the thumbnail decoder's maximum edge.</summary>
    /// <param name="route">The direct file or interface-dispatched mixed cache route.</param>
    [Theory]
    [InlineData("path")]
    [InlineData("cache")]
    public void ThinImagesRetainEveryPixelBeyondTheThumbnailEdge(string route)
    {
        const int width = 9001;
        var pixels = new byte[width * 4];
        for (var index = 0; index < width; index++)
        {
            pixels[index * 4] = (byte)(index % 251);
            pixels[index * 4 + 1] = 83;
            pixels[index * 4 + 2] = 157;
            pixels[index * 4 + 3] = 255;
        }
        var payload = ImageWriter.WritePngToMemory(width, 1, pixels);
        using var fixture = new LooseImageThumbnailFixture(payload);

        var image = Decode(route, fixture, payload, TestContext.Current.CancellationToken);

        Assert.Equal((width, 1, 32), (image.Width, image.Height, image.Depth));
        Assert.Equal(pixels, image.Rgba);
        AssertFileRetainedAndUnlocked(fixture.SourcePath, payload);
    }

    /// <summary>Pre-cancellation wins before an exclusively held source can be reopened and leaves supplied bytes unchanged.</summary>
    /// <param name="route">The file, byte-buffer, interface, or mixed-source-cache entry point.</param>
    [Theory]
    [InlineData("path")]
    [InlineData("bytes")]
    [InlineData("source")]
    [InlineData("cache")]
    public void PreCancellationPreservesTheSourceAndExactToken(string route)
    {
        var payload = CabinetThumbnailImages.Gif();
        var borrowed = payload.ToArray();
        using var fixture = new LooseImageThumbnailFixture(payload);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.Cancel();

        using (var owner = File.Open(fixture.SourcePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var failure = Assert.ThrowsAny<OperationCanceledException>(() =>
                Decode(route, fixture, borrowed, cancellation.Token));
            Assert.Equal(cancellation.Token, failure.CancellationToken);
            Assert.Equal(payload.LongLength, owner.Length);
        }

        Assert.Equal(payload, borrowed);
        AssertFileRetainedAndUnlocked(fixture.SourcePath, payload);
    }

    /// <summary>An admitted truncated first frame retains its decoder failure and releases all owned file cursors.</summary>
    /// <param name="route">The file, byte-buffer, interface, or mixed-source-cache entry point.</param>
    [Theory]
    [InlineData("path")]
    [InlineData("bytes")]
    [InlineData("source")]
    [InlineData("cache")]
    public void FirstFrameFailurePreservesBorrowedInput(string route)
    {
        var payload = CabinetThumbnailImages.DeclaredBmp(2, 2);
        var borrowed = payload.ToArray();
        using var fixture = new LooseImageThumbnailFixture(payload);

        Assert.ThrowsAny<ImageFormatException>(() =>
            Decode(route, fixture, borrowed, TestContext.Current.CancellationToken));

        Assert.Equal(payload, borrowed);
        AssertFileRetainedAndUnlocked(fixture.SourcePath, payload);
    }

    /// <summary>DDS remains an application interpretation, including its source depth and alpha-only channel expansion.</summary>
    /// <param name="route">The encoded-buffer or interface-dispatched mixed cache entry point.</param>
    [Theory]
    [InlineData("bytes")]
    [InlineData("cache")]
    public void AlphaOnlyDdsRetainsItsSourceDepthAndChannels(string route)
    {
        var payload = CabinetThumbnailImages.Dds()[..129];
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(20), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(80), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(88), 8);
        payload.AsSpan(92, 12).Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(104), 255);
        payload[128] = 128;
        using var fixture = new LooseImageThumbnailFixture(payload);

        var image = Decode(route, fixture, payload, TestContext.Current.CancellationToken);

        Assert.Equal((1, 1, 8), (image.Width, image.Height, image.Depth));
        Assert.Equal(new byte[] { 255, 255, 255, 128 }, image.Rgba);
        AssertFileRetainedAndUnlocked(fixture.SourcePath, payload);
    }

    /// <summary>Exercises the actual public overload or texture interface and retires the cache before returning pixels.</summary>
    /// <param name="route">The declared test entry point.</param>
    /// <param name="fixture">The retained loose-file occurrence with a misleading suffix.</param>
    /// <param name="bytes">The caller-owned encoded input used by the byte overload.</param>
    /// <param name="token">The exact caller cancellation token.</param>
    /// <returns>The operation's independent full-resolution pixels.</returns>
    private static CanvasImage Decode(string route, LooseImageThumbnailFixture fixture, byte[] bytes, CancellationToken token)
    {
        using var cache = route == "cache" ? new TextureSourceCache() : null;
        ITextureSource source = cache is null ? LooseTextureSource.Instance : cache;
        return route switch
        {
            "path" => LooseImageFile.Decode(fixture.SourcePath, token),
            "bytes" => LooseImageFile.Decode(bytes, "renamed.sbg", token),
            "source" or "cache" => source.Decode(fixture.Reference, token),
            _ => throw new ArgumentOutOfRangeException(nameof(route))
        };
    }

    /// <summary>Checks that a returned or failed decode released its cursor while preserving the original source bytes.</summary>
    /// <param name="path">The fixture-owned file supplied to the decoder.</param>
    /// <param name="expected">The complete original small payload.</param>
    private static void AssertFileRetainedAndUnlocked(string path, byte[] expected)
    {
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(expected.LongLength, exclusive.Length);
        var actual = new byte[expected.Length];
        exclusive.ReadExactly(actual);
        Assert.Equal(expected, actual);
    }
}
