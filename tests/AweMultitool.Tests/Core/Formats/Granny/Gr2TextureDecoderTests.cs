using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Images;

namespace AweMultitool.Tests.Core.Formats.Granny;

public sealed class Gr2TextureDecoderTests
{
    [Fact]
    public void RawLayoutDecodesPackedComponentsAndRowPadding()
    {
        int[] shifts = [8, 4, 0, 12];
        int[] bits = [4, 4, 4, 4];
        byte[] pixels =
        [
            0x0f, 0xf8, 0x00, 0x80, 0xcc, 0xcc,
            0xf0, 0x7f, 0xff, 0xff, 0xdd, 0xdd
        ];

        var texture = Gr2TextureDecoder.DecodeRaw(
            "argb4444", 2, 2, 6, 2, shifts, bits, pixels, TestContext.Current.CancellationToken);
        var decoded = LooseImageFile.Decode(texture.PngBytes, texture.Name, TestContext.Current.CancellationToken).Rgba;

        Assert.Equal(
            new byte[]
            {
                136, 0, 255, 255, 0, 0, 0, 136,
                255, 255, 0, 119, 255, 255, 255, 255
            },
            decoded);
        Assert.True(texture.HasTransparency);
        Assert.True(texture.HasSoftAlpha);
    }

    [Fact]
    public void RawLayoutDefaultsAnAbsentAlphaChannelToOpaque()
    {
        int[] shifts = [16, 8, 0, 0];
        int[] bits = [8, 8, 8, 0];

        var texture = Gr2TextureDecoder.DecodeRaw(
            "bgr888", 1, 1, 3, 3, shifts, bits, [0x33, 0x22, 0x11], TestContext.Current.CancellationToken);
        var decoded = LooseImageFile.Decode(texture.PngBytes, texture.Name, TestContext.Current.CancellationToken).Rgba;

        Assert.Equal(new byte[] { 0x11, 0x22, 0x33, 0xff }, decoded);
        Assert.False(texture.HasTransparency);
        Assert.False(texture.HasSoftAlpha);
    }

    [Fact]
    public void Dxt3DecodesFourBitAlphaAndCropsEdgeBlocks()
    {
        var block = new byte[16];
        for (var pixel = 0; pixel < 16; pixel++)
        {
            block[pixel >> 1] |= (byte)(pixel << ((pixel & 1) * 4));
        }

        block[8] = 0x00;
        block[9] = 0xf8; // RGB565 red

        var texture = Gr2TextureDecoder.DecodeS3tc("dxt3", 3, 2, 2, block, TestContext.Current.CancellationToken);
        var decoded = LooseImageFile.Decode(texture.PngBytes, texture.Name, TestContext.Current.CancellationToken).Rgba;

        Assert.Equal(3 * 2 * 4, decoded.Length);
        for (var pixel = 0; pixel < 6; pixel++)
        {
            Assert.Equal(255, decoded[pixel * 4]);
            Assert.Equal(0, decoded[pixel * 4 + 1]);
            Assert.Equal(0, decoded[pixel * 4 + 2]);
        }

        Assert.Equal([0, 17, 34, 68, 85, 102],
            Enumerable.Range(0, 6).Select(pixel => decoded[pixel * 4 + 3]));
        Assert.True(texture.HasTransparency);
        Assert.True(texture.HasSoftAlpha);
    }

    [Fact]
    public void Dxt5DecodesInterpolatedAlphaPalette()
    {
        var block = new byte[16];
        block[0] = 255;
        block[1] = 0;
        ulong indices = 0;
        for (var pixel = 0; pixel < 16; pixel++)
        {
            indices |= (ulong)(pixel & 7) << (pixel * 3);
        }

        for (var index = 0; index < 6; index++)
        {
            block[index + 2] = (byte)(indices >> (index * 8));
        }

        block[8] = 0xe0;
        block[9] = 0x07; // RGB565 green

        var texture = Gr2TextureDecoder.DecodeS3tc("dxt5", 4, 4, 3, block, TestContext.Current.CancellationToken);
        var decoded = LooseImageFile.Decode(texture.PngBytes, texture.Name, TestContext.Current.CancellationToken).Rgba;

        Assert.Equal(
            new byte[] { 255, 0, 218, 182, 145, 109, 72, 36 },
            Enumerable.Range(0, 8).Select(pixel => decoded[pixel * 4 + 3]));
        Assert.All(Enumerable.Range(0, 16), pixel =>
        {
            Assert.Equal(0, decoded[pixel * 4]);
            Assert.Equal(255, decoded[pixel * 4 + 1]);
            Assert.Equal(0, decoded[pixel * 4 + 2]);
        });
    }

    [Theory]
    [InlineData(0, 255)]
    [InlineData(1, 0)]
    public void Dxt1SubformatControlsTransparentPaletteEntry(int subFormat, byte expectedAlpha)
    {
        byte[] block =
        [
            0x00, 0x00, // endpoint 0 <= endpoint 1
            0xff, 0xff,
            0xff, 0xff, 0xff, 0xff // every index selects palette entry 3
        ];

        var texture = Gr2TextureDecoder.DecodeS3tc("dxt1", 4, 4, subFormat, block, TestContext.Current.CancellationToken);
        var decoded = LooseImageFile.Decode(texture.PngBytes, texture.Name, TestContext.Current.CancellationToken).Rgba;

        Assert.All(Enumerable.Range(0, 16), pixel =>
            Assert.Equal(expectedAlpha, decoded[pixel * 4 + 3]));
        Assert.Equal(expectedAlpha == 0, texture.HasTransparency);
    }
}
