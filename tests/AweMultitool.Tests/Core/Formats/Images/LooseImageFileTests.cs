using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Media.Images;

namespace AweMultitool.Tests.Core.Formats.Images;

/// <summary>Checks declared image metadata separately from decoded pixel transparency.</summary>
public sealed class LooseImageFileTests
{
    /// <summary>APNG metadata describes authored channels without traversing later frames or losing source bit depth.</summary>
    /// <param name="colorType">The declared PNG channel layout, independent of the in-memory fixture pixel type.</param>
    /// <param name="bitDepth">The authored number of bits per stored channel.</param>
    /// <param name="expectedDepth">The expected total source bits per pixel.</param>
    /// <param name="expectedTransparency">The declared source transparency mechanism.</param>
    /// <param name="animateRoot">Whether the default PNG image belongs to the animation.</param>
    [Theory]
    [InlineData(PngColorType.Rgb, PngBitDepth.Bit8, 24, TransparencyKind.None, true)]
    [InlineData(PngColorType.RgbWithAlpha, PngBitDepth.Bit8, 32, TransparencyKind.AlphaChannel, true)]
    [InlineData(PngColorType.RgbWithAlpha, PngBitDepth.Bit16, 64, TransparencyKind.AlphaChannel, false)]
    public void AnimatedPngKeepsDeclaredHeaderFacts(PngColorType colorType, PngBitDepth bitDepth,
        int expectedDepth, TransparencyKind expectedTransparency, bool animateRoot)
    {
        using var image = new Image<Rgba32>(2, 1, new Rgba32(31, 47, 59, 255));
        using var later = new Image<Rgba32>(2, 1, new Rgba32(0, 0, 255, 128));
        image.Frames.AddFrame(later.Frames.RootFrame);
        image.Metadata.GetPngMetadata().AnimateRootFrame = animateRoot;
        foreach (var frame in image.Frames) frame.Metadata.GetPngMetadata().BlendMethod = PngBlendMethod.Source;
        using var encoded = new MemoryStream();
        image.SaveAsPng(encoded, new PngEncoder { ColorType = colorType, BitDepth = bitDepth });
        encoded.Position = 0;
        var frames = ImageFrameDecoder.InspectFrames(encoded, new ImageFramePolicy(2, 2, 2, 32),
            TestContext.Current.CancellationToken);
        Assert.Equal(2, frames.FrameCount);
        Assert.True(frames.IsComplete);

        WithFile(encoded.ToArray(), "animation.sba", path =>
        {
            var info = Assert.IsType<CanvasInfo>(LooseImageFile.Identify(path));
            Assert.Equal((2, 1, expectedDepth), (info.Width, info.Height, info.Depth));
            Assert.Equal(expectedTransparency, info.Transparency);
            // The opaque default frame must still report declared alpha in the RGBA cases.
            Assert.Equal(255, LooseImageFile.Decode(path, TestContext.Current.CancellationToken).Rgba[3]);
            using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.Equal(encoded.Length, exclusive.Length);
        });
    }

    /// <summary>Preserves explicit TGA alpha bits for transparent, intermediate, and opaque pixels.</summary>
    /// <param name="alpha">The authored pixel alpha; all fixtures still declare an alpha channel.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(128)]
    [InlineData(255)]
    public void TgaDeclarationDoesNotDependOnWhetherPixelsUseAlpha(byte alpha)
    {
        WithFile(Tga(alpha, 8), "texture.sba", path =>
        {
            var info = Assert.IsType<CanvasInfo>(LooseImageFile.Identify(path));
            Assert.Equal((1, 1, 32), (info.Width, info.Height, info.Depth));
            Assert.Equal(TransparencyKind.AlphaChannel, info.Transparency);
            Assert.True(info.HasTransparency);
            Assert.Equal(alpha, LooseImageFile.Decode(path).Rgba[3]);
            Assert.Equal(alpha != byte.MaxValue, LooseImageFile.Encode(path, null, TestContext.Current.CancellationToken).HasTransparency);
        });
    }

    /// <summary>Does not turn unspecified generic alpha metadata into an invented TGA declaration.</summary>
    [Fact]
    public void TgaWithoutDeclaredAlphaBitsRemainsWithoutDeclaredTransparency()
    {
        WithFile(Tga(255, 0), "texture.tga", path =>
        {
            var info = Assert.IsType<CanvasInfo>(LooseImageFile.Identify(path));
            Assert.Equal(32, info.Depth);
            Assert.Equal(TransparencyKind.None, info.Transparency);
            Assert.False(info.HasTransparency);
        });
    }

    /// <summary>Uses the sniffed PNG channel declaration for transparent and opaque pixels despite a TGA extension.</summary>
    /// <param name="alpha">The stored alpha value; all fixtures declare RGBA channels.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(128)]
    [InlineData(255)]
    public void RenamedPngPreservesItsOwnAlphaDeclaration(byte alpha)
    {
        WithFile(ImageWriter.WritePngToMemory(1, 1, [31, 47, 59, alpha]), "texture.tga", path =>
        {
            var info = Assert.IsType<CanvasInfo>(LooseImageFile.Identify(path));
            Assert.True(info.HasTransparency);
            Assert.Equal(TransparencyKind.AlphaChannel, info.Transparency);
            Assert.Equal(alpha, LooseImageFile.Decode(path).Rgba[3]);
            Assert.Equal(alpha != byte.MaxValue, LooseImageFile.Encode(path, null, TestContext.Current.CancellationToken).HasTransparency);
        });
    }

    /// <summary>Does not infer transparency from RGB PNG storage or a misleading TGA extension.</summary>
    [Fact]
    public void RenamedRgbPngDoesNotDeclareAnAlphaChannel()
    {
        // Independently authored IHDR color type 2 and one RGB scanline with no transparency chunk.
        var bytes = Convert.FromHexString("89504E470D0A1A0A0000000D4948445200000001000000010802000000907753DE0000000C49444154789C6390D7B7060000FA008AC1DFFED50000000049454E44AE426082");
        WithFile(bytes, "texture.tga", path =>
        {
            var info = Assert.IsType<CanvasInfo>(LooseImageFile.Identify(path));
            Assert.False(info.HasTransparency);
            Assert.Equal(TransparencyKind.None, info.Transparency);
            Assert.Equal(255, LooseImageFile.Decode(path).Rgba[3]);
        });
    }

    /// <summary>Preserves the alpha mechanism declared by PNG grayscale-plus-alpha storage.</summary>
    [Fact]
    public void GrayscalePngPreservesItsAlphaChannelDeclaration()
    {
        // Independently authored IHDR color type 4 and one grayscale/alpha scanline.
        var bytes = Convert.FromHexString("89504E470D0A1A0A0000000D4948445200000001000000010804000000B51C0C020000000B49444154789C63D06F000000E100B08E131BF90000000049454E44AE426082");
        WithFile(bytes, "texture.sba", path =>
        {
            var info = Assert.IsType<CanvasInfo>(LooseImageFile.Identify(path));
            Assert.True(info.HasTransparency);
            Assert.Equal(TransparencyKind.AlphaChannel, info.Transparency);
            Assert.Equal(128, LooseImageFile.Decode(path).Rgba[3]);
        });
    }

    /// <summary>Uses tRNS keys and palette entries even when the sole decoded pixel is opaque.</summary>
    /// <param name="hex">An independently authored PNG header, metadata chunks, and opaque scanline.</param>
    /// <param name="expected">The mechanism represented by the identified metadata.</param>
    [Theory]
    [InlineData("89504E470D0A1A0A0000000D4948445200000001000000010802000000907753DE0000000674524E53001F002F003B0E0CEF3B0000000C49444154789C63606060000000040001F61738550000000049454E44AE426082", TransparencyKind.ColorKey)]
    [InlineData("89504E470D0A1A0A0000000D49484452000000010000000108000000003A7E9B550000000274524E53002FDD42F0610000000A49444154789C636000000002000148AFA4710000000049454E44AE426082", TransparencyKind.ColorKey)]
    [InlineData("89504E470D0A1A0A0000000D494844520000000100000001080300000028CB34BB00000009504C54451F2F3B4551628291A374D521F90000000374524E53FF80007F6D68780000000A49444154789C636000000002000148AFA4710000000049454E44AE426082", TransparencyKind.AlphaChannel)]
    [InlineData("89504E470D0A1A0A0000000D494844520000000100000001080300000028CB34BB00000006504C54451F2F3B4551624511EDBE0000000274524E53FF00E5B7304A0000000A49444154789C636000000002000148AFA4710000000049454E44AE426082", TransparencyKind.ColorKey)]
    [InlineData("89504E470D0A1A0A0000000D494844520000000100000001080300000028CB34BB00000003504C54451F2F3B131708DE0000000A49444154789C636000000002000148AFA4710000000049454E44AE426082", TransparencyKind.None)]
    [InlineData("89504E470D0A1A0A0000000D494844520000000100000001080300000028CB34BB00000003504C54451F2F3B131708DE0000000174524E53FF6DE437EB0000000A49444154789C636000000002000148AFA4710000000049454E44AE426082", TransparencyKind.None)]
    public void PngTransparencyMetadataDoesNotRequireAMatchingImagePixel(string hex, TransparencyKind expected)
    {
        WithFile(Convert.FromHexString(hex), "texture.tga", path =>
        {
            var info = Assert.IsType<CanvasInfo>(LooseImageFile.Identify(path));
            Assert.Equal(expected, info.Transparency);
            Assert.Equal(expected != TransparencyKind.None, info.HasTransparency);
            Assert.Equal(255, LooseImageFile.Decode(path).Rgba[3]);
            Assert.False(LooseImageFile.Encode(path, null, TestContext.Current.CancellationToken).HasTransparency);
        });
    }

    /// <summary>Preserves null identification for unsupported bytes and a truncated TGA header.</summary>
    [Fact]
    public void MalformedAndTruncatedInputsStillHaveNoHeaderFacts()
    {
        WithFile("bad"u8.ToArray(), "texture.tga", path => Assert.Null(LooseImageFile.Identify(path)));
        WithFile(Tga(128, 8)[..10], "texture.tga", path => Assert.Null(LooseImageFile.Identify(path)));
    }

    /// <summary>Creates one uncompressed true-color TGA pixel with independently authored header bits.</summary>
    /// <param name="alpha">The stored pixel alpha value.</param>
    /// <param name="alphaBits">The low descriptor bits declaring the alpha mechanism.</param>
    /// <returns>An 18-byte TGA header followed by one BGRA pixel.</returns>
    private static byte[] Tga(byte alpha, byte alphaBits)
    {
        var bytes = new byte[22];
        bytes[2] = 2;
        bytes[12] = 1;
        bytes[14] = 1;
        bytes[16] = 32;
        bytes[17] = (byte)(0x20 | alphaBits);
        bytes[18] = 59;
        bytes[19] = 47;
        bytes[20] = 31;
        bytes[21] = alpha;
        return bytes;
    }

    /// <summary>Inspects one private fixture and removes only the file and empty directory it created.</summary>
    /// <param name="bytes">The authored source bytes.</param>
    /// <param name="name">The exact basename used to check format sniffing.</param>
    /// <param name="inspect">Assertions against the actual reader and encoder.</param>
    private static void WithFile(byte[] bytes, string name, Action<string> inspect)
    {
        var directory = Directory.CreateTempSubdirectory("awt-image-metadata-");
        var path = Path.Combine(directory.FullName, name);
        try
        {
            File.WriteAllBytes(path, bytes);
            inspect(path);
            Assert.Equal(bytes, File.ReadAllBytes(path));
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(directory.FullName);
        }
    }
}
