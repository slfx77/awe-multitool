using System.Security.Cryptography;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Operations;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks exact RGBA16 DDS consumption through actual Models and thumbnail preparation and original-byte export.</summary>
/// <remarks>These portable checks establish PNG16 ownership and admission, not GPU sampling or interactive visual parity.</remarks>
public sealed class NativeGlbRgba16DdsTests
{
    /// <summary>Both preparation routes retain exact low words, transparent RGB and the authored partial mip chain without PNG fallback.</summary>
    /// <param name="thumbnail">Whether to invoke the actual thumbnail preparation route.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreparationRetainsExactWordsMipsAndOriginalExport(bool thumbnail)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "RGBA16 model.glb");
        var original = NativeGlbRgba16DdsFixture.Create();
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(path, original, token);
        var prepared = Prepare(path, thumbnail, token);

        Assert.Null(prepared.NativeUnsupportedReason);
        Assert.Null(prepared.Document);
        Assert.Equal(1, prepared.Triangles);
        Assert.Equal(SHA256.HashData(original), prepared.SourceGlbSha256.ToArray());
        var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
        Assert.Equal(path, scene.SourceIdentity);
        Assert.True(NativeGlbAdmission.TryAdmit(scene, null, false, out var reason, token), reason);
        Assert.True(NativeModelThumbnailAdmission.TryAdmit(prepared, out var thumbnailScene, out var sceneIndex,
            out reason, token), reason);
        Assert.Same(scene, thumbnailScene);
        Assert.Equal(scene.DefaultSceneIndex, sceneIndex);
        var primitive = Assert.Single(Assert.Single(scene.Meshes).Primitives);
        var material = scene.Materials[Assert.IsType<int>(primitive.MaterialIndex)];
        Assert.Equal("RGBA16 surface", material.Name);
        Assert.True(material.Unlit);
        var binding = Assert.IsType<SceneTextureBinding>(material.Texture);
        Assert.Equal(1, binding.ImageIndex);
        Assert.Equal(new SceneSampler(SceneTextureWrap.ClampToEdge, SceneTextureWrap.MirroredRepeat,
            SceneTextureFilter.NearestMipmapNearest, SceneTextureFilter.Nearest), scene.Samplers[binding.SamplerIndex]);
        Assert.Equal(2, scene.Images.Count);
        Assert.Equal(NativeGlbDdsFixture.FallbackPng, scene.Images[0].CopyContent());
        var image = scene.Images[binding.ImageIndex];
        Assert.Null(image.Source);
        Assert.Equal("authored rgba16 mip chain", image.Name);
        AssertPixels(image.CopyContent(), 4, NativeGlbRgba16DdsFixture.BasePixels);
        var lower = Assert.Single(image.MipLevels);
        Assert.Equal((2, 2), (lower.Width, lower.Height));
        AssertPixels(lower.CopyContent(), 2, NativeGlbRgba16DdsFixture.MipPixels);

        await File.WriteAllTextAsync(path, "source generation replaced after preparation", token);
        var exported = await AweOperations.ExportModelAsync(new ModelExportRequest(prepared,
            Path.Combine(directory.Root, "export"), "selected RGBA16"), token);
        Assert.Equal(1, exported.Triangles);
        Assert.Equal(original, await File.ReadAllBytesAsync(exported.OutputPath!, token));
        Assert.Equal(original, prepared.GetGlb(token).Glb);
        Assert.Same(prepared.GetGlb(token).Glb, prepared.GetExportGlb(token).Glb);
        Assert.Equal(SHA256.HashData(original), prepared.SourceGlbSha256.ToArray());
        Assert.Same(scene, prepared.SharedScene);
        Assert.Equal(path, scene.SourceIdentity);
        AssertPixels(image.CopyContent(), 4, NativeGlbRgba16DdsFixture.BasePixels);
        AssertPixels(lower.CopyContent(), 2, NativeGlbRgba16DdsFixture.MipPixels);
    }

    /// <summary>Typeless and floating-point DDS storage retains an explicit native refusal despite a valid alternate PNG.</summary>
    /// <param name="format">The unsupported DXGI identity: 9 is typeless; 10 is floating-point.</param>
    /// <param name="thumbnail">Whether to invoke the actual thumbnail preparation route.</param>
    [Theory]
    [InlineData(9, false)]
    [InlineData(9, true)]
    [InlineData(10, false)]
    [InlineData(10, true)]
    public async Task UnsupportedWordFormatsDoNotSilentlySelectPng(int format, bool thumbnail)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "unsupported RGBA16.glb");
        var original = NativeGlbRgba16DdsFixture.Create(format);
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(path, original, token);
        var prepared = Prepare(path, thumbnail, token);

        Assert.Null(prepared.SharedScene);
        Assert.Null(prepared.Document);
        Assert.False(string.IsNullOrWhiteSpace(prepared.NativeUnsupportedReason));
        Assert.Equal(SHA256.HashData(original), prepared.SourceGlbSha256.ToArray());
        await File.WriteAllTextAsync(path, "unsupported source generation replaced", token);
        Assert.Equal(original, prepared.GetGlb(token).Glb);
        Assert.Equal(original, prepared.GetExportGlb(token).Glb);
    }

    /// <summary>A short final sixteen-bit word is malformed input, not a capability fallback to the available PNG.</summary>
    /// <param name="thumbnail">Whether to invoke the actual thumbnail preparation route.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TruncatedAuthoredTailRejectsPreparation(bool thumbnail)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "truncated RGBA16.glb");
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(path, NativeGlbRgba16DdsFixture.Create(truncatedTail: true), token);

        Assert.Throws<InvalidDataException>(() => Prepare(path, thumbnail, token));
    }

    /// <summary>Invokes the existing Models or thumbnail source preparation without bypassing application import policy.</summary>
    /// <param name="path">The original fixture path.</param><param name="thumbnail">Whether to prepare thumbnail content.</param>
    /// <param name="token">The test's source preparation lifetime.</param>
    /// <returns>The owned application preparation for the original GLB bytes.</returns>
    private static ModelPreviewPreparation Prepare(string path, bool thumbnail, CancellationToken token)
    {
        var request = new ModelPreviewRequest(ModelSource.Glb, path, "RGBA16 model");
        return thumbnail ? ModelPreviewBuilder.PrepareThumbnail(request, null, token).Model
            : ModelPreviewBuilder.Prepare(request, cancellationToken: token);
    }

    /// <summary>Reads every PNG16 channel through ImageSharp's full-precision pixel type without an RGBA8 intermediate.</summary>
    /// <param name="png">One scene-owned encoded mip level.</param><param name="edge">Its exact square extent.</param>
    /// <param name="expected">Independent source-order RGBA words.</param>
    private static void AssertPixels(byte[] png, int edge, Rgba64[] expected)
    {
        Assert.True(png.Length > 25);
        Assert.Equal(16, png[24]);
        using var image = Image.Load<Rgba64>(png);
        Assert.Equal((edge, edge), (image.Width, image.Height));
        var actual = new Rgba64[edge * edge];
        image.CopyPixelDataTo(actual);
        Assert.Equal(expected, actual);
    }
}
