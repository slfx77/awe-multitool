using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Tests.Core.Browsing;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace AweMultitool.Tests.Core.Formats.Images;

/// <summary>Checks file-stream image decoding against the existing byte decoder without relying on filename extensions.</summary>
public sealed class LooseImageStreamTests
{
    /// <summary>Preserves BMP and JPEG pixels through the legacy byte and file overloads, releasing every file cursor.</summary>
    /// <param name="jpeg">Whether to use a JPEG under a DDS suffix or a BMP under a generation-three image suffix.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SniffedFilesMatchBufferedPixelsAndReleaseTheirStreams(bool jpeg)
    {
        var payload = jpeg ? CreateJpeg() : CabinetThumbnailImages.Bmp(31);
        var name = jpeg ? "texture.dds" : "texture.sbg";
#pragma warning disable xUnit1051 // This compatibility regression intentionally exercises the legacy overload without a token.
        var expected = LooseImageFile.Decode(payload, name);
#pragma warning restore xUnit1051
        WithFile(payload, name, path =>
        {
            var info = Assert.IsType<CanvasInfo>(LooseImageFile.Identify(path));
            Assert.Equal((expected.Width, expected.Height), (info.Width, info.Height));
            Assert.Equal(TransparencyKind.None, info.Transparency);
            AssertFileRetainedAndUnlocked(path, payload);

            var actual = LooseImageFile.Decode(path);

            Assert.Equal((expected.Width, expected.Height, expected.Depth), (actual.Width, actual.Height, actual.Depth));
            Assert.Equal(expected.Rgba, actual.Rgba);
            AssertFileRetainedAndUnlocked(path, payload);
        });
    }

    /// <summary>A truncated native image retains its decode failure type while both metadata and decode paths release their cursors.</summary>
    [Fact]
    public void MalformedFilePreservesBufferedFailureAndReleasesItsStream()
    {
        var payload = CabinetThumbnailImages.Bmp()[..30];
        var expectedFailure = Record.Exception(() => LooseImageFile.Decode(payload, "truncated.png", TestContext.Current.CancellationToken));
        Assert.NotNull(expectedFailure);
        WithFile(payload, "truncated.png", path =>
        {
            Assert.Null(LooseImageFile.Identify(path));
            AssertFileRetainedAndUnlocked(path, payload);

            var actualFailure = Record.Exception(() => LooseImageFile.Decode(path, TestContext.Current.CancellationToken));

            Assert.Equal(expectedFailure.GetType(), actualFailure?.GetType());
            AssertFileRetainedAndUnlocked(path, payload);
        });
    }

    /// <summary>Encodes six distinct opaque pixels into a small JPEG whose actual lossy pixels are compared between decoder entry points.</summary>
    /// <returns>The complete independently encoded JPEG bytes.</returns>
    private static byte[] CreateJpeg()
    {
        using var image = new Image<Rgb24>(3, 2);
        image[0, 0] = new Rgb24(17, 31, 47);
        image[1, 0] = new Rgb24(61, 79, 97);
        image[2, 0] = new Rgb24(113, 127, 149);
        image[0, 1] = new Rgb24(163, 179, 193);
        image[1, 1] = new Rgb24(211, 227, 241);
        image[2, 1] = new Rgb24(251, 67, 13);
        using var stream = new MemoryStream();
        image.SaveAsJpeg(stream);
        return stream.ToArray();
    }

    /// <summary>Creates one isolated file for the supplied assertions and removes only that file and its empty directory.</summary>
    /// <param name="payload">The complete small encoded image or deliberately malformed header.</param>
    /// <param name="name">The misleading filename used to verify content detection.</param>
    /// <param name="inspect">Assertions against the real path entry points.</param>
    private static void WithFile(byte[] payload, string name, Action<string> inspect)
    {
        var directory = Directory.CreateTempSubdirectory("awt-image-stream-");
        var path = Path.Combine(directory.FullName, name);
        try
        {
            File.WriteAllBytes(path, payload);
            inspect(path);
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(directory.FullName);
        }
    }

    /// <summary>Checks exclusive reopening and exact byte retention after the decoder's borrowed cursor has closed.</summary>
    /// <param name="path">The file retained by the test's owner.</param>
    /// <param name="expected">The original small payload, including any malformed bytes.</param>
    private static void AssertFileRetainedAndUnlocked(string path, byte[] expected)
    {
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(expected.LongLength, exclusive.Length);
        var actual = new byte[expected.Length];
        exclusive.ReadExactly(actual);
        Assert.Equal(expected, actual);
    }
}
