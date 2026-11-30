// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Text.Json;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks original material values, explicit projection assumptions and native metadata without image or file access.</summary>
public sealed class OmtModelMaterialTests
{
    /// <summary>A lit two-sided material retains exact words and sorting fields without inventing engine state.</summary>
    [Fact]
    public void LitSourceRetainsFactorsClockwiseCullAndUnrepresentedSorting()
    {
        var original = Material(1);
        var polygon = Polygon(twoSided: 1, priority: -7, correction: 0.25f, backCorrection: -0.5f, reference: 2);

        var result = OmtModelMaterialBuilder.Build(original, polygon, null, 5, TestContext.Current.CancellationToken);

        var material = result.Material;
        var source = Assert.IsType<SceneMaterialSource>(material.Source);
        Assert.False(source.Unlit);
        Assert.Equal(SceneLightingModel.Lambert, source.LightingModel);
        Assert.Equal(new Vector4(32767 / 65535f, 32768 / 65535f, 0, 0.75f), source.BaseColor);
        Assert.Equal(new Vector3(1 / 65535f, 257 / 65535f, 1), source.EmissiveColor);
        Assert.Equal(new Vector3(7 / 65535f, 8 / 65535f, 9 / 65535f), source.SpecularColor);
        Assert.Equal(new Vector3(10 / 65535f, 11 / 65535f, 12 / 65535f), source.AmbientColor);
        var state = Assert.IsType<SceneRenderState>(material.RenderState);
        Assert.Equal(SceneCullMode.None, state.Cull);
        Assert.Equal(SceneFaceWinding.Clockwise, state.FrontFace);
        Assert.Null(state.Blend);
        Assert.Null(state.AlphaTest);
        Assert.Null(state.Depth);
        Assert.Null(state.DrawOrder);
        Assert.True(material.DoubleSided);
        Assert.Contains(result.Diagnostics, item => item.Code == "awt.omt.material.lighting-projection");
        Assert.Contains(result.Diagnostics, item => item.Code == "awt.omt.material.flags-unrepresented");
        Assert.Contains(result.Diagnostics, item => item.Code == "awt.omt.material.sorting-unrepresented");
        Assert.All(result.NativeStates, row =>
        {
            Assert.Equal(new SceneElementRef(SceneElementKind.Material, 5), row.Target);
            Assert.False(row.HasRawContent);
        });
        using var json = JsonDocument.Parse(result.NativeStates[0].PayloadJson);
        var data = json.RootElement;
        Assert.Equal(0x3E800000u, data.GetProperty("inverseAlphaBits").GetUInt32());
        Assert.Equal(32767, data.GetProperty("diffuseU16")[0].GetInt32());
        Assert.Equal(32768, data.GetProperty("diffuseU16")[1].GetInt32());
        Assert.Equal(-7, data.GetProperty("priorityKey").GetInt32());
        Assert.Equal(0x3E800000u, data.GetProperty("correctSortingBits").GetUInt32());
        Assert.Equal(0xBF000000u, data.GetProperty("backCorrectSortingBits").GetUInt32());
    }

    /// <summary>The labeled texture convention retains the binding and original tint while producing replacement RGB and multiplied alpha.</summary>
    [Fact]
    public void TextureLayerUsesExplicitLegacyConventionAndMissingBindingIsDiagnosed()
    {
        var original = Material(2);
        var polygon = Polygon();
        var binding = new SceneTextureBinding(7, 3)
        {
            TextureCoordinateSet = 2,
            Transform = new SceneTextureTransform(new Vector2(0.25f, 0.5f), new Vector2(2, 3))
        };

        var result = OmtModelMaterialBuilder.Build(original, polygon, binding, 0, TestContext.Current.CancellationToken);

        var source = Assert.IsType<SceneMaterialSource>(result.Material.Source);
        var layer = Assert.Single(source.Layers);
        Assert.Equal(binding, layer.Binding);
        Assert.Equal(new Vector4(0.2f, 0.4f, 0.6f, 0.375f),
            layer.Evaluate(new Vector4(0.2f, 0.4f, 0.6f, 0.5f), source.BaseColor));
        Assert.Equal(new Vector4(32767 / 65535f, 32768 / 65535f, 0, 0.75f), source.BaseColor);
        Assert.Equal(SceneCullMode.Back, result.Material.RenderState!.Cull);
        Assert.Contains(result.Diagnostics, item => item.Code == "awt.omt.material.texture-combiner-assumption");

        var unresolved = OmtModelMaterialBuilder.Build(original, polygon, null, 0, TestContext.Current.CancellationToken);
        Assert.Empty(unresolved.Material.Source!.Layers);
        Assert.Contains(unresolved.Diagnostics, item => item.Code == "awt.omt.material.texture-unresolved");
        using var json = JsonDocument.Parse(unresolved.NativeStates[0].PayloadJson);
        Assert.Equal(0x43616E76u, json.RootElement.GetProperty("textureLink").GetProperty("chunkTypeCode").GetUInt32());
        Assert.Equal(-19, json.RootElement.GetProperty("textureLink").GetProperty("chunkId").GetInt32());
    }

    /// <summary>Nonfinite alpha and unknown raster flags fail closed; pre-cancellation prevents a projection.</summary>
    [Fact]
    public void UnsupportedFlagsAndNonfiniteAlphaDoNotBecomeDefaultMaterials()
    {
        var token = TestContext.Current.CancellationToken;
        var polygon = Polygon();
        var nonfinite = Material(0, alphaBits: 0x7FC12345u);
        Assert.Throws<NotSupportedException>(() => OmtModelMaterialBuilder.Build(nonfinite, polygon, null, 0, token));
        Assert.Equal(0x7FC12345u, nonfinite.Source!.InverseAlphaBits);
        Assert.Throws<NotSupportedException>(() => OmtModelMaterialBuilder.Build(Material(0, noFog: 2), polygon, null, 0, token));
        Assert.Throws<NotSupportedException>(() => OmtModelMaterialBuilder.Build(Material(1, gouraud: 2), polygon, null, 0, token));
        Assert.Throws<NotSupportedException>(() => OmtModelMaterialBuilder.Build(Material(2, shaded: 2), polygon, null, 0, token));
        Assert.Throws<NotSupportedException>(() => OmtModelMaterialBuilder.Build(Material(2, contain: 2), polygon, null, 0, token));
        Assert.Throws<NotSupportedException>(() => OmtModelMaterialBuilder.Build(Material(0), Polygon(twoSided: 2), null, 0, token));
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.Equal(canceled.Token, Assert.ThrowsAny<OperationCanceledException>(() =>
            OmtModelMaterialBuilder.Build(Material(0), polygon, null, 0, canceled.Token)).CancellationToken);
    }

    /// <summary>Large trailers split below the native text cap and finite out-of-range source opacity remains original.</summary>
    [Fact]
    public void TrailerSegmentsRoundTripAndOnlyPortableOpacityIsClamped()
    {
        var trailer = new byte[192 * 1024 + 5];
        trailer[1] = 3;
        trailer[192 * 1024 - 1] = 0xA5;
        trailer[192 * 1024] = 0x5A;
        trailer[^1] = 0xFF;
        var original = Material(0, alphaBits: 0xBF800000u, trailer: trailer);

        var result = OmtModelMaterialBuilder.Build(original, Polygon(), null, 2, TestContext.Current.CancellationToken);

        Assert.True(result.Material.Source!.Unlit);
        Assert.Equal(2f, result.Material.Source.BaseColor.W);
        Assert.Equal(1f, result.Material.BaseColor.W);
        Assert.Contains(result.Diagnostics, item => item.Code == "awt.omt.material.opacity-summary");
        var segments = result.NativeStates.Where(row => row.Kind == "awt.omt.material.trailer").ToArray();
        Assert.Equal(2, segments.Length);
        var reconstructed = new byte[trailer.Length];
        foreach (var segment in segments)
        {
            Assert.InRange(segment.PayloadJson.Length, 1, SceneNativeState.MaximumPayloadCharacters);
            using var json = JsonDocument.Parse(segment.PayloadJson);
            var offset = json.RootElement.GetProperty("offset").GetInt32();
            var length = json.RootElement.GetProperty("length").GetInt32();
            var bytes = Convert.FromBase64String(json.RootElement.GetProperty("bytes").GetString()!);
            Assert.Equal(length, bytes.Length);
            bytes.CopyTo(reconstructed, offset);
        }
        Assert.Equal(trailer, reconstructed);
    }

    /// <summary>Creates literal strict source metadata independently of any portable material interpretation.</summary>
    /// <param name="type">The supported source material declaration.</param>
    /// <param name="alphaBits">Original inverse-alpha bits.</param>
    /// <param name="noFog">Original no-fog flag.</param>
    /// <param name="gouraud">Original Gouraud flag for lit forms.</param>
    /// <param name="shaded">Original shaded flag for type two.</param>
    /// <param name="contain">Original texture selector for type two.</param>
    /// <param name="trailer">The optional complete original trailer.</param>
    /// <returns>A material whose deliberately generic preview fields cannot supply the expected source values.</returns>
    private static OmMaterial Material(int type, uint alphaBits = 0x3E800000u, ushort noFog = 0,
        ushort gouraud = 1, ushort shaded = 1, ushort contain = 1, byte[]? trailer = null)
    {
        var lit = type != 0;
        var fields = type switch { 0 => 16, 1 => 36, _ => 50 };
        return new OmMaterial
        {
            Name = "source material",
            Version = 1,
            MaterialType = type,
            Diffuse = Vector3.One,
            Alpha = 1,
            Source = new OmMaterialSource(alphaBits, noFog, new OmMaterialRgb16(32767, 32768, 0),
                lit ? new OmMaterialRgb16(1, 257, 65535) : null,
                lit ? new OmMaterialRgb16(7, 8, 9) : null,
                lit ? new OmMaterialRgb16(10, 11, 12) : null,
                lit ? gouraud : null, type == 2 ? shaded : null, type == 2 ? contain : null,
                type == 2 ? new OmStreamLinkSource(1, 0x43616E76u, -19) : null,
                fields, trailer ?? [0, 3])
        };
    }

    /// <summary>Creates only the polygon material variant fields used by this adapter.</summary>
    /// <param name="twoSided">Original culling declaration.</param>
    /// <param name="priority">Original authored priority.</param>
    /// <param name="correction">Original front sorting correction.</param>
    /// <param name="backCorrection">Original back sorting correction.</param>
    /// <param name="reference">Original sorting reference selector.</param>
    /// <returns>A literal polygon; no geometry is required to project its material state.</returns>
    private static OmPolygon Polygon(ushort twoSided = 0, short priority = 0, float correction = 0,
        float backCorrection = 0, short reference = 0) => new()
        {
            Vertices = [],
            TwoSided = twoSided != 0,
            Source = new OmPolygonSourceMetadata(twoSided, 0, priority, 42, correction, backCorrection, reference,
            1, new OmStreamLinkSource(1, 0x33444D61u, 19))
        };
}
