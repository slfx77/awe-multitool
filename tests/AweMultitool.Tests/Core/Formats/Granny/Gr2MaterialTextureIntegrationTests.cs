// SPDX-License-Identifier: 0BSD
using System.Text.Json;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Formats.Mesh;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks that preview, conversion and undecoded inspection consume the same explicit source policy.</summary>
public sealed class Gr2MaterialTextureIntegrationTests
{
    /// <summary>A qualified type-two root without Maps remains untextured in every preparation path.</summary>
    [Fact]
    public void PreparedPreviewConversionAndInspectionUseQualifiedLookup()
    {
        var source = Gr2ModelAppearanceBuilderTests.TexturedModel(1);
        var token = TestContext.Current.CancellationToken;
        var profile = QualifiedProfile();
        var generic = Assert.IsType<ModelDocument>(Gr2ModelAppearanceBuilder.Build(source, "model", cancellationToken: token));
        Assert.Single(generic.Images);
        var converted = Assert.IsType<ModelDocument>(Gr2ModelAppearanceBuilder.Build(source, "model",
            cancellationToken: token, materialProfile: profile));
        var preview = Assert.IsType<ModelPreviewPreparation>(Gr2ModelAppearanceBuilder.Prepare(source, "model",
            cancellationToken: token, materialProfile: profile));
        var inspected = Assert.IsType<ModelDocument>(Gr2ModelAppearanceBuilder.Inspect(source, "model",
            _ => throw new InvalidOperationException("No texture is selected by the source helper."), null, null, null,
            profile, token));
        foreach (var document in new[] { converted, Assert.IsType<ModelDocument>(preview.SharedScene), inspected })
        {
            Assert.Empty(document.Images);
            Assert.Null(Assert.Single(document.Materials).Texture);
            Assert.Equal(generic.Meshes[0].Primitives[0].Indices, document.Meshes[0].Primitives[0].Indices);
            using var extras = JsonDocument.Parse(document.ExtrasJson!);
            var selection = Assert.Single(extras.RootElement.GetProperty("aweGr2MaterialTextureSelections").EnumerateArray());
            Assert.Equal(Gr2MaterialTextureSelection.LcpType2Policy, selection.GetProperty("policy").GetString());
            Assert.Equal(JsonValueKind.Null, selection.GetProperty("textureAddress").ValueKind);
            Assert.Empty(selection.GetProperty("mapOccurrences").EnumerateArray());
            Assert.Equal(Gr2MaterialTextureProfile.LibraryRevision, extras.RootElement
                .GetProperty("aweGr2MaterialTextureEvidence").GetProperty("library").GetProperty("sha256").GetString());
        }
        var input = Assert.Single(inspected.NativeStates, state => state.Kind == "awt.gr2.material-input");
        using var mapping = JsonDocument.Parse(input.PayloadJson);
        Assert.Equal(Gr2MaterialTextureSelection.LcpType2Policy, mapping.RootElement.GetProperty("interpretation").GetString());
        Assert.Equal("untextured", mapping.RootElement.GetProperty("textureSelection").GetString());
    }

    /// <summary>Lookup metadata retains original repeated-child occurrence order after serialization.</summary>
    [Fact]
    public void SelectedMapOccurrenceSurvivesMetadataSerialization()
    {
        var fixture = new Gr2MaterialTextureFixture([null, 0], [[("Opacity", 1), ("BaseColor", 1)], []]);
        var token = TestContext.Current.CancellationToken;
        var selection = Gr2MaterialTextureSelection.SelectLcpType2(fixture.Root, token);
        var row = Gr2MaterialTextureMetadata.Create(7, fixture.Root.Address, selection, token);
        using var retained = JsonDocument.Parse(row.ToJsonString());
        Assert.Equal(7, retained.RootElement.GetProperty("materialOrdinal").GetInt32());
        Assert.Equal(1, Assert.Single(retained.RootElement.GetProperty("mapOccurrences").EnumerateArray()).GetInt32());
        Assert.Equal(fixture.TextureAddress(0).Offset,
            retained.RootElement.GetProperty("textureAddress").GetProperty("offset").GetInt32());
    }

    /// <summary>Supplies the pure digest seam with known revision evidence; no installation or executable is created.</summary>
    /// <returns>A qualified test profile whose locality would be established by the source owner in production.</returns>
    private static Gr2MaterialTextureProfile QualifiedProfile() => Assert.IsType<Gr2MaterialTextureProfile>(
        Gr2MaterialTextureProfile.Match("fixture:install/sb_lcp.exe/occurrence:0",
            Gr2MaterialTextureProfile.ExecutableLength, Convert.FromHexString(Gr2MaterialTextureProfile.ExecutableRevision),
            "fixture:install/granny2.dll/occurrence:0", Gr2MaterialTextureProfile.LibraryLength,
            Convert.FromHexString(Gr2MaterialTextureProfile.LibraryRevision), TestContext.Current.CancellationToken));
}
