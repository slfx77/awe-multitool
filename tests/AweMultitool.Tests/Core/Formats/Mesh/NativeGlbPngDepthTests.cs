using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;
using AweMultitool.CLI;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks preserved sixteen-bit PNG ownership through actual application preparation, capture admission and export.</summary>
/// <remarks>These portable consumer checks establish delivery of the original image to Shared GPU admission.
/// Native decoding, precision, filtering and rendered output remain separate Windows renderer checks.</remarks>
public sealed class NativeGlbPngDepthTests
{
    // Independent filter-zero RGBA16 PNG: (1200,1201,ffff,8000), (3400,3401,0000,ffff).
    private const string Png16 = "iVBORw0KGgoAAAANSUhEUgAAAAIAAAABEAYAAACksqPJAAAAGUlEQVR4nGMQYhBi/P+/gcGEwYSRgeH/fwAj/QULHBBoWwAAAABJRU5ErkJggg==";
    // The same encoded samples with an illegal zero-width IHDR and its correctly recalculated CRC.
    private const string ZeroWidthPng16 = "iVBORw0KGgoAAAANSUhEUgAAAAAAAAABEAYAAACgR3P0AAAAGUlEQVR4nGMQYhBi/P+/gcGEwYSRgeH/fwAj/QULHBBoWwAAAABJRU5ErkJggg==";

    /// <summary>Models and thumbnail preparation retain exact PNG channels for both color and data texture uses.</summary>
    /// <param name="thumbnail">Whether the actual application thumbnail preparation entry point is used.</param>
    /// <param name="normalMap">Whether the PNG is bound as a linear-data normal map instead of base color.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task PreparationCaptureAndExportRetainOriginalSixteenBitTexture(bool thumbnail, bool normalMap)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "sixteen-bit texture.glb");
        var original = TexturedGlb(Png16, normalMap);
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(path, original, token);
        var request = new ModelPreviewRequest(ModelSource.Glb, path, "sixteen-bit texture");
        var prepared = thumbnail
            ? ModelPreviewBuilder.PrepareThumbnail(request, null, token).Model
            : ModelPreviewBuilder.Prepare(request, cancellationToken: token);

        Assert.Null(prepared.NativeUnsupportedReason);
        Assert.Null(prepared.Document);
        Assert.Equal(1, prepared.Triangles);
        var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
        Assert.Equal(path, scene.SourceIdentity);
        var primitive = Assert.Single(Assert.Single(scene.Meshes).Primitives);
        Assert.NotNull(primitive.MaterialIndex);
        var material = scene.Materials[primitive.MaterialIndex.Value];
        var binding = Assert.IsType<SceneTextureBinding>(normalMap ? material.NormalTexture : material.Texture);
        Assert.Equal(0, binding.ImageIndex);
        Assert.Equal(Convert.FromBase64String(Png16), Assert.Single(scene.Images).CopyContent());
        Assert.True(NativeGlbAdmission.TryAdmit(scene, null, false, out var reason, token), reason);
        Assert.True(NativeModelThumbnailAdmission.TryAdmit(prepared, out var portraitScene, out var sceneIndex,
            out reason, token), reason);
        Assert.Same(scene, portraitScene);
        Assert.Equal(scene.DefaultSceneIndex, sceneIndex);

        var checkedMaterials = 0;
        Assert.True(CaptureCommand.TryAdmitNativeScene(null, scene, null, null, false,
            (admitted, state, cancellationToken) =>
            {
                checkedMaterials++;
                Assert.Same(scene, admitted);
                Assert.Null(state);
                Assert.Equal(token, cancellationToken);
                Assert.Equal(Convert.FromBase64String(Png16), Assert.Single(admitted.Images).CopyContent());
            }, out var captureScene, out reason, token), reason);
        Assert.Same(scene, captureScene);
        Assert.Equal(1, checkedMaterials);

        // Replacing the source does not replace the retained sixteen-bit image or original export bytes.
        await File.WriteAllTextAsync(path, "source replaced after preparation", token);
        var exported = await AweOperations.ExportModelAsync(new ModelExportRequest(prepared,
            Path.Combine(directory.Root, "export"), "selected sixteen-bit texture"), token);
        Assert.Equal(original, await File.ReadAllBytesAsync(exported.OutputPath!, token));
        Assert.Equal(original, prepared.GetExportGlb(token).Glb);
        Assert.Equal(Convert.FromBase64String(Png16), Assert.Single(scene.Images).CopyContent());
    }

    /// <summary>A malformed PNG dimension header fails preparation instead of becoming a native or original-byte fallback scene.</summary>
    /// <param name="thumbnail">Whether the actual thumbnail preparation entry point is used.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MalformedSixteenBitPngHeaderIsRejected(bool thumbnail)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "invalid sixteen-bit texture.glb");
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(path, TexturedGlb(ZeroWidthPng16, false), token);
        var request = new ModelPreviewRequest(ModelSource.Glb, path, "invalid texture");

        Assert.Throws<InvalidDataException>(() =>
        {
            if (thumbnail) ModelPreviewBuilder.PrepareThumbnail(request, null, token);
            else ModelPreviewBuilder.Prepare(request, cancellationToken: token);
        });
    }

    /// <summary>Reuses independently authored animated geometry while replacing its texture with a self-contained PNG payload.</summary>
    /// <param name="png">The complete PNG encoded as base64, including intentionally malformed fixtures.</param>
    /// <param name="normalMap">Whether to retain the fixture's data binding or select ordinary base-color sampling.</param>
    /// <returns>A binary glTF with unchanged geometry, animation and buffer bytes.</returns>
    private static byte[] TexturedGlb(string png, bool normalMap)
    {
        var source = NativeGlbNormalMappingTests.NormalMappedGlb();
        var oldLength = BinaryPrimitives.ReadInt32LittleEndian(source.AsSpan(12, 4));
        var root = JsonNode.Parse(source.AsSpan(20, oldLength))!.AsObject();
        root["images"] = new JsonArray(new JsonObject
        {
            ["name"] = "authored sixteen-bit texture",
            ["uri"] = "data:image/png;base64," + png
        });
        if (!normalMap)
        {
            var material = root["materials"]![0]!.AsObject();
            material.Remove("normalTexture");
            material["pbrMetallicRoughness"]!["baseColorTexture"] = new JsonObject { ["index"] = 0 };
        }
        var json = Encoding.UTF8.GetBytes(root.ToJsonString());
        var paddedLength = checked((json.Length + 3) & ~3);
        var result = new byte[checked(source.Length - oldLength + paddedLength)];
        source.AsSpan(0, 20).CopyTo(result);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(8, 4), result.Length);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(12, 4), paddedLength);
        result.AsSpan(20, paddedLength).Fill(32);
        json.CopyTo(result, 20);
        source.AsSpan(20 + oldLength).CopyTo(result.AsSpan(20 + paddedLength));
        return result;
    }
}
