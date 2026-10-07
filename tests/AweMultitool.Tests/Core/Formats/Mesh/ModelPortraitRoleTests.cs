using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks explicit character framing without anatomy, independently of skinning or model names.</summary>
public sealed class ModelPortraitRoleTests
{
    /// <summary>Full-model fallback preserves all geometry while the explicit role determines the projected authored front.</summary>
    /// <param name="isCharacter">Characters face right; props retain their lower-left isometric presentation.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitRoleControlsFullModelDirectionWithoutFaceLandmarks(bool isCharacter)
    {
        var bounds = new Bounds3(new Vector3(-4, -2, -3), new Vector3(3, 6, 2));

        var frame = ModelPortraitFraming.CreateFullModel(bounds, .75f, isCharacter);

        Assert.False(frame.Lens.IsPerspective);
        var center = Project(frame, bounds.Center);
        var front = Project(frame, bounds.Center - Vector3.UnitZ) - center;
        Assert.InRange(Math.Abs(center.X), 0, .00001f);
        Assert.InRange(Math.Abs(center.Y), 0, .00001f);
        Assert.True(isCharacter ? front.X > 0 : front.X < 0,
            "The explicit role must choose character-right or object-left even without facial landmarks.");
        Assert.True(front.Y < 0, "Negative clip Y places the authored front below the frame center.");
        for (var index = 0; index < 8; index++)
        {
            var corner = new Vector3((index & 1) == 0 ? bounds.Minimum.X : bounds.Maximum.X,
                (index & 2) == 0 ? bounds.Minimum.Y : bounds.Maximum.Y,
                (index & 4) == 0 ? bounds.Minimum.Z : bounds.Maximum.Z);
            var projected = Project(frame, corner);
            Assert.InRange(projected.X, -1.00001f, 1.00001f);
            Assert.InRange(projected.Y, -1.00001f, 1.00001f);
            Assert.InRange(projected.Z, -.00001f, 1.00001f);
        }
        if (!isCharacter)
            Assert.Equal(frame.ViewProjection, ModelPortraitFraming.CreateFullModel(bounds, .75f).ViewProjection);
    }

    /// <summary>A static unskinned source can be explicitly presented as a character without changing source geometry or content identity.</summary>
    [Fact]
    public async Task ExplicitCharacterRoleSurvivesPreparationWithoutSkinOrAnatomy()
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "unregistered-character.ase");
        await File.WriteAllTextAsync(path, AseSourceAppearanceFixture.Ase(true), token);
        var request = new ModelPreviewRequest(ModelSource.Ase, path, "Character");
        Assert.False(request.IsCharacter);
        var ordinary = ModelPreviewBuilder.PrepareThumbnail(request, directory.Root, token);

        var character = ModelPreviewBuilder.PrepareThumbnail(request with { IsCharacter = true }, directory.Root, token);

        Assert.False(ordinary.IsCharacter);
        Assert.True(character.IsCharacter);
        Assert.Equal(ordinary.ContentHash, character.ContentHash);
        var ordinaryScene = Assert.IsType<ModelDocument>(ordinary.Model.SharedScene);
        var characterScene = Assert.IsType<ModelDocument>(character.Model.SharedScene);
        Assert.Empty(characterScene.Skins);
        Assert.Empty(characterScene.Animations);
        Assert.Null(ModelPortraitBinding.TryCreate(characterScene, token));
        Assert.Equal(ordinary.Model.Triangles, character.Model.Triangles);
        Assert.Equal(ordinaryScene.Meshes.SelectMany(mesh => mesh.Primitives).SelectMany(primitive => primitive.Vertices),
            characterScene.Meshes.SelectMany(mesh => mesh.Primitives).SelectMany(primitive => primitive.Vertices));
        Assert.Equal(ordinaryScene.Nodes.Select(node => node.LocalTransform),
            characterScene.Nodes.Select(node => node.LocalTransform));
    }

    /// <summary>Projects a source point with the exact camera matrix returned to native rendering.</summary>
    /// <param name="frame">The production orthographic fallback frame.</param>
    /// <param name="point">A source-space point in the full-model bounds.</param>
    /// <returns>Normalized clip coordinates for direction and containment assertions.</returns>
    private static Vector4 Project(CameraFrame frame, Vector3 point) =>
        Vector4.Transform(new Vector4(point, 1), frame.ViewProjection);
}
