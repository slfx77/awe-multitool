// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks that exact companion registration reaches native, inspection and compatibility conversion.</summary>
public sealed class GrnCompanionMaterialIntegrationTests
{
    /// <summary>The common preparation uses the registration identity and keeps its evidence through legacy export adaptation.</summary>
    [Fact]
    public void NativeAndCompatibilityConversionRetainLightingAndOriginalMaterialEvidence()
    {
        var model = Source();
        var binding = Material();
        var calls = 0;
        GrnOmtMaterialBinding? Resolve(string name)
        {
            Assert.Equal("authored-material", name);
            calls++;
            return binding;
        }

        var native = Assert.IsType<ModelDocument>(GrnModelAppearanceBuilder.Build(model, "model",
            cancellationToken: TestContext.Current.CancellationToken, resolveMaterial: Resolve));
        var prepared = Assert.IsType<GrnPreparedModel>(GrnModelBuilder.PrepareModel(model, "model",
            cancellationToken: TestContext.Current.CancellationToken, resolveMaterial: Resolve));
        var legacy = prepared.ToLegacyDocument(TestContext.Current.CancellationToken);
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForExport(legacy, out var adapted, out var reason,
            TestContext.Current.CancellationToken), reason);
        var converted = Assert.IsType<ModelDocument>(adapted);

        Assert.Equal(2, calls);
        Assert.False(Assert.Single(native.Materials).Unlit);
        Assert.False(Assert.Single(legacy.Materials).Unlit);
        Assert.False(Assert.Single(converted.Materials).Unlit);
        Assert.NotEmpty(native.Diagnostics);
        Assert.Equal(legacy.Diagnostics.Select(item => item.Code), converted.Diagnostics.Select(item => item.Code));
        Assert.Contains(native.NativeStates, state => state.RawByteLength > 0);
        Assert.Contains(converted.NativeStates, state => state.CopyRawContent().AsSpan().SequenceEqual(binding.OriginalBytes.Span));
        Assert.Empty(converted.Images);
        Assert.Empty(converted.Samplers);
    }

    /// <summary>Inspection carries the lighting declaration while leaving texture choice and alpha preparation unresolved.</summary>
    [Fact]
    public void InspectionRetainsUnresolvedImagesAlongsideTheAuthoredLightingDeclaration()
    {
        var document = Assert.IsType<ModelDocument>(GrnModelAppearanceBuilder.Inspect(Source(), null, "model",
            _ => [], false, "fixture:model.grn", null, TestContext.Current.CancellationToken,
            _ => Material()));

        var material = Assert.Single(document.Materials);
        Assert.False(material.Unlit);
        Assert.NotNull(material.Source!.RequiredPreparation);
        Assert.False(material.Source.Unlit);
        Assert.Null(material.Texture);
        Assert.Empty(document.Images);
        Assert.Contains(document.NativeStates, state => state.CopyRawContent().AsSpan().SequenceEqual(Material().OriginalBytes.Span));
    }

    /// <summary>Callers with no companion interpretation retain their prior unlit material behavior.</summary>
    [Fact]
    public void UnboundSourceKeepsItsExistingPresentation()
    {
        var native = Assert.IsType<ModelDocument>(GrnModelAppearanceBuilder.Build(Source(), "model",
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.True(Assert.Single(native.Materials).Unlit);
        Assert.DoesNotContain(native.NativeStates, state => state.RawByteLength > 0 &&
            state.CopyRawContent().AsSpan().SequenceEqual(Material().OriginalBytes.Span));
    }

    /// <summary>Reuses the independent metadata fixture but changes its color material to reference the sole texture slot.</summary>
    /// <returns>A valid skinned source whose filename deliberately differs from its registration name.</returns>
    private static GrannyFile Source()
    {
        var section = GrnTextureSourceIdentityTests.Source("authored-material", @"D:\Artist\different-image.bmp");
        var records = section.Records.Select(record => record.Code == 0x0d02
            ? new GrannyRecord { Tag = 0xca5e0d03, Payload = TextureLink(), DescendantCount = 0 }
            : record).ToArray();
        return new GrannyFile
        {
            Name = "model.grn",
            Sections = [new GrannySection
            { Tag = GrannyFile.BodySectionTag, Records = records }]
        };
    }

    /// <summary>Encodes the existing material-to-texture form with the original one-based slot identity.</summary>
    /// <returns>The owned three-word texture reference.</returns>
    private static byte[] TextureLink()
    {
        var bytes = new byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), 1);
        return bytes;
    }

    /// <summary>Builds a revision-one type-two material with Gouraud and shading enabled, without an image link.</summary>
    /// <returns>An exact parsed material binding with its original payload and location.</returns>
    private static GrnOmtMaterialBinding Material()
    {
        var bytes = new byte[42];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, 1);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(2), 2);
        for (var offset = 16; offset < 22; offset += 2)
        {
            BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(offset), ushort.MaxValue);
        }
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(34), 1);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(36), 1);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(40), 3);
        return new GrnOmtMaterialBinding(OmMaterialFile.ParseSource(bytes, "authored-material",
            TestContext.Current.CancellationToken), new SceneSourceLocation("fixture:model.omt", "entry:2", 8, bytes.Length),
            bytes, 5, 2);
    }
}
