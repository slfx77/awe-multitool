using System.Security.Cryptography;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Media.Images;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks compressed DDS adoption through actual Models and thumbnail preparation plus registered original-byte export.</summary>
/// <remarks>These portable consumer checks do not claim GPU sampling or interactive viewer acceptance.</remarks>
public sealed class NativeGlbDdsAdoptionTests
{
    /// <summary>Both application entry points prefer DDS over PNG while retaining authored mip pixels, sampler state and original exports.</summary>
    /// <param name="format">Zero means legacy DXT1; 98 and 99 mean typed BC7 UNORM and sRGB.</param>
    /// <param name="thumbnail">Whether to invoke the application's actual thumbnail preparation route.</param>
    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(98, false)]
    [InlineData(98, true)]
    [InlineData(99, false)]
    [InlineData(99, true)]
    public async Task CompressedTextureRetainsAuthoredPixelsAndOriginalExport(int format, bool thumbnail)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "compressed model.glb");
        var bytes = NativeGlbDdsFixture.Create(format);
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(path, bytes, token);
        var request = new ModelPreviewRequest(ModelSource.Glb, path, "compressed model");
        var prepared = thumbnail
            ? ModelPreviewBuilder.PrepareThumbnail(request, null, token).Model
            : ModelPreviewBuilder.Prepare(request, cancellationToken: token);

        Assert.Null(prepared.NativeUnsupportedReason);
        Assert.Null(prepared.Document);
        Assert.Equal(1, prepared.Triangles);
        Assert.Equal(SHA256.HashData(bytes), prepared.SourceGlbSha256.ToArray());
        var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
        Assert.Equal(path, scene.SourceIdentity);
        Assert.True(NativeGlbAdmission.TryAdmit(scene, null, false, out var reason, token), reason);
        var primitive = Assert.Single(Assert.Single(scene.Meshes).Primitives);
        var material = scene.Materials[Assert.IsType<int>(primitive.MaterialIndex)];
        Assert.True(material.Unlit);
        var binding = Assert.IsType<SceneTextureBinding>(material.Texture);
        Assert.Equal(1, binding.ImageIndex);
        Assert.Equal(new SceneSampler(SceneTextureWrap.ClampToEdge, SceneTextureWrap.MirroredRepeat,
            SceneTextureFilter.NearestMipmapNearest, SceneTextureFilter.Nearest), scene.Samplers[binding.SamplerIndex]);
        Assert.Equal(2, scene.Images.Count);
        Assert.Equal(NativeGlbDdsFixture.FallbackPng, scene.Images[0].CopyContent());
        var image = scene.Images[binding.ImageIndex];
        Assert.Null(image.Source);
        Assert.Equal("authored mip chain", image.Name);
        AssertPixels(image.CopyContent(), 4, format == 0 ? [255, 0, 0, 255] : [201, 41, 81, 255]);
        var lower = Assert.Single(image.MipLevels);
        Assert.Equal((2, 2), (lower.Width, lower.Height));
        AssertPixels(lower.CopyContent(), 2, format == 0 ? [0, 0, 255, 255] : [11, 31, 211, 255]);

        // A changed source cannot replace the bytes already owned by this selected preview or its export.
        await File.WriteAllTextAsync(path, "source replaced after preparation", token);
        var exported = await AweOperations.ExportModelAsync(new ModelExportRequest(prepared,
            Path.Combine(directory.Root, "export"), "selected compressed"), token);
        Assert.Equal(1, exported.Triangles);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(exported.OutputPath!, token));
        Assert.Equal(bytes, prepared.GetGlb(token).Glb);
        Assert.Same(prepared.GetGlb(token).Glb, prepared.GetExportGlb(token).Glb);
        Assert.Same(scene, prepared.SharedScene);
    }

    /// <summary>Unimplemented DDS identities retain explicit native rejection and original bytes despite an available PNG fallback.</summary>
    /// <param name="format">Typeless BC7 or BC6H, neither admitted by the native DDS adapter.</param>
    [Theory]
    [InlineData(97)]
    [InlineData(95)]
    public void UnsupportedDdsDoesNotSilentlySubstitutePng(int format)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "unsupported DDS.glb");
        var bytes = NativeGlbDdsFixture.Create(format);
        File.WriteAllBytes(path, bytes);
        var token = TestContext.Current.CancellationToken;
        var prepared = ModelPreviewBuilder.Prepare(new ModelPreviewRequest(ModelSource.Glb, path, "unsupported DDS"),
            cancellationToken: token);

        Assert.Null(prepared.SharedScene);
        Assert.False(string.IsNullOrWhiteSpace(prepared.NativeUnsupportedReason));
        Assert.Equal(bytes, prepared.GetGlb(token).Glb);
        Assert.Equal(bytes, prepared.GetExportGlb(token).Glb);
    }

    /// <summary>Checks every normalized texel against independently authored compression endpoints without accepting resized mip substitutes.</summary>
    /// <param name="png">The scene-owned encoded level.</param><param name="edge">The expected square dimension.</param>
    /// <param name="rgba">The exact four stored channel values expected for every texel.</param>
    private static void AssertPixels(byte[] png, int edge, byte[] rgba)
    {
        using var input = new MemoryStream(png, writable: false);
        var decoded = ImageFrameDecoder.Decode(input, edge * edge, edge, TestContext.Current.CancellationToken);
        Assert.Equal((edge, edge), (decoded.Width, decoded.Height));
        Assert.Equal(Enumerable.Repeat(rgba, edge * edge).SelectMany(pixel => pixel), decoded.Pixels.ToArray());
    }
}
