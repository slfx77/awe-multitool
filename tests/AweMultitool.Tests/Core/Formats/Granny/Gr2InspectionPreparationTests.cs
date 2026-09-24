// SPDX-License-Identifier: 0BSD
using System.Numerics;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Tests.Core.Formats.Mesh;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks that inspection shares full rig, placement and geometry preparation while refusing legacy appearance output.</summary>
public sealed class Gr2InspectionPreparationTests
{
    /// <summary>Rigid and skinned repeated placements keep the same geometry, exact transforms and complete influences.</summary>
    /// <param name="skinned">Whether fixture geometry uses skinning instead of rigid attachments.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SharedPreparationPreservesGeometryAndIndependentRigs(bool skinned)
    {
        var tree = Gr2ModelAppearanceBuilderTests.MultipleModels(skinned);
        var expected = Assert.IsType<Gr2PreparedModel>(Gr2ModelBuilder.PrepareModel(tree, "model",
            cancellationToken: TestContext.Current.CancellationToken));
        var actual = Assert.IsType<Gr2PreparedModel>(Gr2ModelBuilder.InspectModel(tree, "model",
            sourceIdentity: "fixture:model/occurrence:3", cancellationToken: TestContext.Current.CancellationToken));
        Assert.False(expected.IsInspection);
        Assert.Null(expected.SourceImages);
        Assert.Null(expected.SourceMaterials);
        Assert.Empty(expected.NativeStates);
        Assert.True(actual.IsInspection);
        Assert.Empty(actual.Textures);
        Assert.Empty(actual.SourceImages!);
        Assert.Equal(expected.Materials.Count, actual.SourceMaterials!.Count);
        Assert.Equal("fixture:model/occurrence:3", actual.SourceIdentity);
        Assert.Equal(expected.Nodes.Count, actual.Nodes.Count);
        for (var index = 0; index < expected.Nodes.Count; index++)
        {
            var before = expected.Nodes[index];
            var after = actual.Nodes[index];
            Assert.Equal(before.Name, after.Name);
            Assert.Equal(before.Transform, after.Transform);
            Assert.Equal(before.LocalTrs, after.LocalTrs);
            Assert.Equal(before.MeshIndex, after.MeshIndex);
            Assert.Equal(before.SkinIndex, after.SkinIndex);
            Assert.Equal(before.ChildNodeIndices, after.ChildNodeIndices);
        }
        Assert.Equal(expected.Skins.Count, actual.Skins.Count);
        for (var index = 0; index < expected.Skins.Count; index++)
        {
            Assert.Equal(expected.Skins[index].JointNodeIndices, actual.Skins[index].JointNodeIndices);
            Assert.Equal(expected.Skins[index].InverseBindMatrices, actual.Skins[index].InverseBindMatrices);
        }
        Assert.Equal(expected.Meshes.Count, actual.Meshes.Count);
        for (var index = 0; index < expected.Meshes.Count; index++)
        {
            Assert.Equal(expected.Meshes[index].Primitives.Count, actual.Meshes[index].Primitives.Count);
            for (var primitive = 0; primitive < expected.Meshes[index].Primitives.Count; primitive++)
            {
                var before = expected.Meshes[index].Primitives[primitive];
                var after = actual.Meshes[index].Primitives[primitive];
                Assert.Equal(before.MaterialIndex, after.MaterialIndex);
                Assert.Equal(before.Vertices, after.Vertices);
                Assert.Equal(before.Indices, after.Indices);
                Assert.Equal(before.VertexSkin?.Count, after.VertexSkin?.Count);
                for (var vertex = 0; vertex < (before.VertexSkin?.Count ?? 0); vertex++)
                {
                    Assert.Equal(before.VertexSkin![vertex].Joints, after.VertexSkin![vertex].Joints);
                    Assert.Equal(before.VertexSkin[vertex].Weights, after.VertexSkin[vertex].Weights);
                    Assert.Equal(before.VertexSkin[vertex].AllInfluences, after.VertexSkin[vertex].AllInfluences);
                }
            }
        }
        Assert.Throws<NotSupportedException>(() => actual.ToLegacyDocument(TestContext.Current.CancellationToken));
        Assert.NotNull(expected.ToLegacyDocument(TestContext.Current.CancellationToken));
    }

    /// <summary>Explicit clips retain the same times, matrix channels and TRS channels through either material purpose.</summary>
    [Fact]
    public void ExplicitAnimationUsesTheExistingPreparation()
    {
        var tree = Gr2BindShearFixture.Create(true, Matrix4x4.Identity, shearedPlacement: true);
        var clips = Gr2AnimationReader.Read(Gr2TypeTree.Parse(Gr2Container.Parse(Gr2RootPlacementFixture.Create(), "idle.gr2")));
        var expected = Assert.IsType<Gr2PreparedModel>(Gr2ModelBuilder.PrepareModel(tree, "model", sourceAnimations: clips,
            cancellationToken: TestContext.Current.CancellationToken));
        var actual = Assert.IsType<Gr2PreparedModel>(Gr2ModelBuilder.InspectModel(tree, "model", sourceAnimations: clips,
            animationSourceIdentity: "fixture:idle/occurrence:2", cancellationToken: TestContext.Current.CancellationToken));
        var before = Assert.Single(expected.SkeletalAnimations);
        var after = Assert.Single(actual.SkeletalAnimations);
        Assert.Equal("fixture:idle/occurrence:2", actual.AnimationSourceIdentity);
        Assert.Equal(before.Name, after.Name);
        Assert.Equal(before.Duration, after.Duration);
        Assert.Equal(before.Tracks.Count, after.Tracks.Count);
        Assert.Equal(before.MatrixTracks.Count, after.MatrixTracks.Count);
        for (var index = 0; index < before.Tracks.Count; index++)
        {
            Assert.Equal(before.Tracks[index].NodeIndex, after.Tracks[index].NodeIndex);
            Assert.Equal(before.Tracks[index].Times, after.Tracks[index].Times);
            Assert.Equal(before.Tracks[index].Translations, after.Tracks[index].Translations);
            Assert.Equal(before.Tracks[index].Rotations, after.Tracks[index].Rotations);
            Assert.Equal(before.Tracks[index].Scales, after.Tracks[index].Scales);
        }
        for (var index = 0; index < before.MatrixTracks.Count; index++)
        {
            Assert.Equal(before.MatrixTracks[index].NodeIndex, after.MatrixTracks[index].NodeIndex);
            Assert.Equal(before.MatrixTracks[index].Times, after.MatrixTracks[index].Times);
            Assert.Equal(before.MatrixTracks[index].Matrices, after.MatrixTracks[index].Matrices);
            Assert.Equal(before.MatrixTracks[index].Interpolation, after.MatrixTracks[index].Interpolation);
            Assert.Equal(before.MatrixTracks[index].CurveDurationSeconds, after.MatrixTracks[index].CurveDurationSeconds);
        }
        Assert.NotEmpty(before.TransformBases);
        Assert.Equal(before.TransformBases.Count, after.TransformBases.Count);
        for (var index = 0; index < before.TransformBases.Count; index++)
        {
            Assert.Equal(before.TransformBases[index].NodeIndex, after.TransformBases[index].NodeIndex);
            Assert.Equal(before.TransformBases[index].PostTransform, after.TransformBases[index].PostTransform);
        }
    }

    /// <summary>Malformed encoded texture bodies remain inspectable without ever calling the conversion decoder.</summary>
    [Fact]
    public void TexturedPreparationRetainsUndecodedSourceImages()
    {
        var tree = Gr2ModelAppearanceBuilderTests.TexturedModel(99);
        var actual = Assert.IsType<Gr2PreparedModel>(Gr2ModelBuilder.InspectModel(tree, "model",
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.True(actual.IsInspection);
        Assert.Empty(actual.Textures);
        Assert.NotEmpty(actual.SourceImages!);
        Assert.All(actual.SourceMaterials!, material =>
            Assert.Equal("awt.gr2.material-preparation", material.Source!.RequiredPreparation!.Code));
        Assert.Throws<NotSupportedException>(() => actual.ToLegacyDocument(TestContext.Current.CancellationToken));
        Assert.DoesNotContain(typeof(Gr2PreparedModel).GetFields(System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public),
            field => typeof(Delegate).IsAssignableFrom(field.FieldType));
    }
}
