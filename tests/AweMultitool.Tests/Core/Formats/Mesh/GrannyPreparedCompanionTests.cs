// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Mesh.Sources;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Png.Chunks;
using SixLabors.ImageSharp.Formats.Tga;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks shared encoding through the registered Granny reader's retained loose-companion adapter.</summary>
public sealed class GrannyPreparedCompanionTests
{
    /// <summary>PNG originals keep their metadata; other art normalizes without losing hidden RGB or soft alpha.</summary>
    /// <param name="png">Whether the companion is an original PNG or uncompressed TGA.</param>
    /// <param name="alpha">The second pixel's binary or intermediate alpha.</param>
    [Theory]
    [InlineData(true, (byte)0)]
    [InlineData(true, (byte)128)]
    [InlineData(false, (byte)0)]
    [InlineData(false, (byte)128)]
    public async Task PreparedLooseArtPreservesPixelsAndOriginalPng(bool png, byte alpha)
    {
        byte[] pixels = [31, 71, 193, 255, 91, 27, 201, alpha];
        using var image = Image.LoadPixelData<Rgba32>(pixels, 2, 1);
        using var encoded = new MemoryStream();
        if (png)
        {
            image.Metadata.GetPngMetadata().TextData.Add(new PngTextData("Comment", "Keep original companion metadata", "", ""));
            await image.SaveAsync(encoded, new PngEncoder(), TestContext.Current.CancellationToken);
        }
        else
            await image.SaveAsync(encoded, new TgaEncoder { BitsPerPixel = TgaBitsPerPixel.Pixel32 }, TestContext.Current.CancellationToken);
        var bytes = encoded.ToArray();
        var original = bytes.ToArray();
        await using var source = new GrannyModelSourceTestSource();
        var model = new ModelSourceItem(source, source.Add("body.grn", []));
        var art = source.Add(png ? "face.png" : "face.tga", bytes);
        using var input = new MemoryStream();
        await using var cache = new AseModelReadCache();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var textures = new GrannyModelSourceTextures(new ModelReadContext(model, input, cache), false, cancellation.Token);

        var prepared = Assert.IsType<AweMultitool.Core.Formats.Mesh.Conversion.ModelTexture>(textures.Resolve("face.bmp"));
        Assert.Equal((2, 1), (prepared.Width, prepared.Height));
        Assert.True(prepared.HasTransparency);
        Assert.Equal(alpha != 0, prepared.HasSoftAlpha);
        using var output = Image.Load<Rgba32>(prepared.PngBytes);
        var actual = new byte[pixels.Length];
        output.CopyPixelDataTo(actual);
        Assert.Equal(pixels, actual);
        if (png) Assert.Equal(original, prepared.PngBytes);
        Assert.Equal(original, bytes);
        Assert.Equal(art.Reference, Assert.Single(source.Opened));
        Assert.Equal(art.Reference, Assert.Single(textures.NativeStates).SourceLocation!.AssetReference);
        Assert.Same(prepared, textures.Resolve("FACE.bmp"));

        await cancellation.CancelAsync();
        var failure = Assert.Throws<OperationCanceledException>(() => textures.Resolve("face.bmp"));
        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.Single(source.Opened);
        Assert.False(source.Disposed);
    }
}
