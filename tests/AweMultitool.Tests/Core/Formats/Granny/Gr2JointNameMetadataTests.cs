// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Text.Json;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Formats.Mesh;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks authored GR2 palette identity separately from generated labels and historical export metadata.</summary>
public sealed class Gr2JointNameMetadataTests
{
    /// <summary>A partial authored palette never promotes generated or blank labels to semantic identities.</summary>
    /// <param name="rootName">An absent, empty or whitespace-only source name.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t ")]
    public void MissingOrBlankNameOmitsTheEntireAuthoredPalette(string? rootName)
    {
        var source = WithRootName(rootName);
        var model = Build(source);
        Assert.Null(Assert.Single(model.Skins).JointNames);
        Assert.Null(Assert.Single(Native(source).Skins).ExtrasJson);
        Assert.True(NativeModelPreviewAdmission.TryAdapt(model, out var adapted, out var reason,
            TestContext.Current.CancellationToken), reason);
        Assert.Null(Assert.Single(adapted.Skins).ExtrasJson);
        if (rootName is null) Assert.Contains(model.Nodes, node => node.Name == "bone0");
    }

    /// <summary>Names retain source case, punctuation and surrounding spaces through both native preparation paths.</summary>
    [Fact]
    public void AuthoredSpellingSurvivesDirectAndLegacyNormalization()
    {
        var source = WithRootName(" bone_00 ");
        var model = Build(source);
        string[] expected = [" bone_00 ", "Bone_28"];
        Assert.Equal(expected, Assert.Single(model.Skins).JointNames);
        AssertPalette(model, Native(source), 0, expected);
        Assert.True(NativeModelPreviewAdmission.TryAdapt(model, out var adapted, out var reason,
            TestContext.Current.CancellationToken), reason);
        AssertPalette(model, adapted, 0, expected);
    }

    /// <summary>Ambiguous unused source names remain visible to consumers instead of being silently suffixed.</summary>
    [Fact]
    public void DuplicateAuthoredNamesRemainDistinctPaletteEntries()
    {
        var source = WithRootName("Bone_00", duplicateRoot: true);
        var model = Build(source);
        string[] expected = ["Bone_00", "Bone_28", "Bone_00"];
        var skin = Assert.Single(model.Skins);
        Assert.Equal(expected, skin.JointNames);
        Assert.NotEqual(skin.JointNodeIndices[0], skin.JointNodeIndices[2]);
        Assert.NotEqual(model.Nodes[skin.JointNodeIndices[0]].Name, model.Nodes[skin.JointNodeIndices[2]].Name);
        AssertPalette(model, Native(source), 0, expected);
    }

    /// <summary>Repeated rig names preserve each placed instance's palette and global node correspondence.</summary>
    [Fact]
    public void MultipleRigsKeepIndependentNamedPalettes()
    {
        var source = Gr2ModelAppearanceBuilderTests.MultipleModels(true);
        var model = Build(source);
        var scene = Native(source);
        Assert.Equal(2, scene.Skins.Count);
        string[] expected = ["Bone_00", "Bone_28"];
        for (var index = 0; index < scene.Skins.Count; index++) AssertPalette(model, scene, index, expected);
        Assert.Empty(scene.Skins[0].JointNodeIndices.Intersect(scene.Skins[1].JointNodeIndices));
        Assert.NotEqual(scene.Nodes[scene.Skins[0].JointNodeIndices[0]].Name,
            scene.Nodes[scene.Skins[1].JointNodeIndices[0]].Name);
        int[] expectedSkins = [0, 1];
        Assert.Equal(expectedSkins, scene.Nodes.Where(node => node.SkinIndex is not null)
            .Select(node => node.SkinIndex!.Value));
    }

    /// <summary>Adding native semantic metadata does not change existing browser or compatibility file bytes.</summary>
    /// <param name="browser">Whether the existing browser projection or full compatibility export is encoded.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AuthoredNamesLeaveHistoricalGlbBytesUnchanged(bool browser)
    {
        var model = Build(WithRootName("Bone_00"));
        var token = TestContext.Current.CancellationToken;
        var named = browser ? GltfModelExporter.BuildBrowserGlbBytes(model, token)
            : GltfModelExporter.BuildExportGlbBytes(model, token);
        Assert.IsType<byte[]>(named.GlbBytes);
        var skin = Assert.Single(model.Skins);
        model.Skins[0] = new ModelSkin
        {
            Name = skin.Name, JointNodeIndices = skin.JointNodeIndices, InverseBindMatrices = skin.InverseBindMatrices,
            LegacyExportInverseBindMatrices = skin.LegacyExportInverseBindMatrices,
            SkeletonRootNodeIndex = skin.SkeletonRootNodeIndex
        };
        var unnamed = browser ? GltfModelExporter.BuildBrowserGlbBytes(model, token)
            : GltfModelExporter.BuildExportGlbBytes(model, token);
        Assert.Equal(named.Triangles, unnamed.Triangles);
        Assert.Equal(named.GlbBytes, unnamed.GlbBytes);
    }

    /// <summary>Requires native semantic names and bindings to retain the exact legacy palette ordering.</summary>
    /// <param name="model">The normalized legacy preparation.</param><param name="scene">Its direct or adapted native equivalent.</param>
    /// <param name="skinIndex">The independently placed rig.</param><param name="expected">Exact authored names in palette order.</param>
    private static void AssertPalette(LegacyModelDocument model, ModelDocument scene, int skinIndex, string[] expected)
    {
        var skin = scene.Skins[skinIndex];
        Assert.Equal(expected, model.Skins[skinIndex].JointNames);
        Assert.Equal(model.Skins[skinIndex].JointNodeIndices, skin.JointNodeIndices);
        Assert.Equal(model.Skins[skinIndex].InverseBindMatrices, skin.InverseBindMatrices);
        using var metadata = JsonDocument.Parse(Assert.IsType<string>(skin.ExtrasJson));
        Assert.Equal(expected, metadata.RootElement.GetProperty("aweJointNames").EnumerateArray()
            .Select(value => value.GetString()));
        foreach (var nodeIndex in skin.JointNodeIndices)
        {
            Assert.Equal(model.Nodes[nodeIndex].Transform, scene.Nodes[nodeIndex].LocalTransform);
            Assert.Equal(model.Nodes[nodeIndex].ChildNodeIndices, scene.Nodes[nodeIndex].Children);
        }
    }

    /// <summary>Builds the ordinary legacy entry point without corpus assets or image resolvers.</summary>
    private static LegacyModelDocument Build(Gr2TypeTree source) =>
        Assert.IsType<LegacyModelDocument>(Gr2ModelBuilder.Build(source, "authored-names",
            cancellationToken: TestContext.Current.CancellationToken));

    /// <summary>Builds the direct native entry point from the same synthetic source.</summary>
    private static ModelDocument Native(Gr2TypeTree source) =>
        Assert.IsType<ModelDocument>(Gr2ModelAppearanceBuilder.Build(source, "authored-names",
            cancellationToken: TestContext.Current.CancellationToken));

    /// <summary>Changes only synthetic source names and optionally adds an unbound duplicate root.</summary>
    /// <param name="rootName">Exact authored root name, or an absent pointer.</param>
    /// <param name="duplicateRoot">Whether the palette includes a third bone sharing the root's source name.</param>
    /// <returns>A fresh reflected tree whose geometry still binds uniquely to Bone_28.</returns>
    private static Gr2TypeTree WithRootName(string? rootName, bool duplicateRoot = false)
    {
        var original = Gr2BindShearFixture.Create(true, Matrix4x4.Identity);
        var data = original.File.Sections[0].Data.ToArray();
        var relocations = original.File.Sections[0].Source.Relocations.ToList();
        relocations.RemoveAll(relocation => relocation.SourceOffset == 2272);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(2272), 0);
        if (rootName is not null)
        {
            Encoding.UTF8.GetBytes(rootName + '\0').CopyTo(data, 7000);
            relocations.Add(new Gr2Relocation(2272, new Gr2Address(0, 7000)));
        }
        if (duplicateRoot)
        {
            // Move the existing two 140-byte records into free fixture space before appending one.
            data.AsSpan(2272, 280).CopyTo(data.AsSpan(3000));
            data.AsSpan(2272, 140).CopyTo(data.AsSpan(3280));
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(2196), 3);
            relocations.RemoveAll(relocation => relocation.SourceOffset == 2200);
            relocations.Add(new Gr2Relocation(2200, new Gr2Address(0, 3000)));
            relocations.Add(new Gr2Relocation(3000, new Gr2Address(0, 7000)));
            relocations.Add(new Gr2Relocation(3140, original.File.Sections[0].Relocations[2412]));
            relocations.Add(new Gr2Relocation(3280, new Gr2Address(0, 7000)));
        }
        return Gr2TypeTree.Parse(new Gr2Container
        {
            Name = "authored-names.gr2", HeaderSize = 0, HeaderFormat = 0, Version = 6, TotalSize = data.Length,
            Crc = 0, SectionArrayOffset = 0, RootTypeDefinition = new Gr2Address(0, 0),
            RootObject = new Gr2Address(0, 2048), TypeTag = 0x8000000b, ExtraTags = [0u, 0u, 0u, 0u],
            Sections = [new Gr2Section
            {
                Index = 0, Compression = Gr2Compression.None, DataOffset = 0, DataSize = data.Length,
                ExpandedDataSize = data.Length, Alignment = 4, First16Bit = data.Length, First8Bit = data.Length,
                RelocationsOffset = 0, Relocations = relocations, MarshallingOffset = 0, Marshalling = [], Data = data
            }]
        });
    }
}
