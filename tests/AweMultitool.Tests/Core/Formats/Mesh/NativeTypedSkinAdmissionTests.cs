using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks AWE's retained Shared-scene boundary with explicit contract fixtures, independently of game-reader or GPU parity.</summary>
/// <remarks>Current game adapters do not author these typed joint declarations. These tests establish
/// application contract adoption only; native material/culling gates and source-engine visual evidence remain separate.</remarks>
public sealed class NativeTypedSkinAdmissionTests
{
    /// <summary>A directly prepared typed joint skin reaches portable native admission without a GLB intermediate.</summary>
    [Fact]
    public void DirectTypedJointSkinRetainsDocumentAndUsesSharedPresentation()
    {
        var token = TestContext.Current.CancellationToken;
        var source = Scene();
        var prepared = ModelPreviewPreparation.FromScene(source, 7, token);

        Assert.Same(source, prepared.SharedScene);
        Assert.Null(prepared.Document);
        Assert.True(prepared.HasContent);
        Assert.Equal(7, prepared.Frames);
        Assert.Equal(1, prepared.Triangles);
        Assert.True(NativeGlbAdmission.TryAdmit(source, 0, false, out var reason, token), reason);
        Assert.True(NativeModelThumbnailAdmission.TryAdmit(prepared, out var thumbnail, out var sceneIndex, out reason, token), reason);
        Assert.Same(source, thumbnail);
        Assert.Equal(0, sceneIndex);
        var evaluator = new ScenePoseEvaluator(source, token);
        var pose = evaluator.CreateWorkspace(0, token);
        evaluator.EvaluateRest(pose, token);
        var presentation = new ScenePresentationWorkspace(source, 0, token);
        Assert.True(presentation.IsCameraAffectedSkin(2));
        presentation.Update(pose, new(new CameraPose(new(0, 0, 10), -Vector3.UnitZ, Vector3.UnitX),
            CameraLens.Perspective(1, .1f, 100), 1), token);

        Assert.Equal(new[] { new Vector3(2, 2, -2), new Vector3(2, -2, -2), new Vector3(4, 0, -2) },
            presentation.GetWorldPositions(0).ToArray());
        Assert.Equal(new Vector3(100, 200, 300), pose.WorldMatrices.Span[2].Translation);
        Assert.Same(source.Nodes[1].Billboard, prepared.SharedScene!.Nodes[1].Billboard);
    }

    /// <summary>Native preparation cannot silently remove typed facing to make an ordinary browser or GLB export succeed.</summary>
    [Fact]
    public void LazyWritersKeepTheirOwnStrictValidation()
    {
        var token = TestContext.Current.CancellationToken;
        var source = Scene();
        var prepared = ModelPreviewPreparation.FromScene(source, 1, token);

        Assert.Throws<InvalidDataException>(() => prepared.GetGlb(token));
        Assert.Throws<InvalidDataException>(() => prepared.GetExportGlb(token));
        Assert.Same(source, prepared.SharedScene);
        Assert.NotNull(prepared.SharedScene!.Nodes[1].Billboard);
        Assert.True(NativeGlbAdmission.TryAdmit(source, 0, false, out var reason, token), reason);
    }

    /// <summary>An explicitly supplied compatibility producer remains separate from complete file-output admission.</summary>
    [Fact]
    public void ExplicitCompatibilityCallbackDoesNotBypassFileWriter()
    {
        var token = TestContext.Current.CancellationToken;
        var source = Scene();
        var calls = 0;
        byte[] compatibility = [7, 8, 9];
        var prepared = ModelPreviewPreparation.FromScene(source, 1, _ =>
        {
            calls++;
            return (compatibility, 1);
        }, token);

        Assert.Equal(0, calls);
        Assert.True(NativeGlbAdmission.TryAdmit(source, 0, false, out var reason, token), reason);
        Assert.Equal(0, calls);
        Assert.Same(compatibility, prepared.GetGlb(token).Glb);
        Assert.Throws<InvalidDataException>(() => prepared.GetExportGlb(token));
        Assert.Equal(1, calls);
        Assert.Same(source, prepared.SharedScene);
    }

    /// <summary>Unsupported mesh-facing and sky-joint combinations remain retained but fail portable presentation explicitly.</summary>
    /// <param name="meshFacing">Whether the skinned mesh itself inherits typed facing.</param>
    /// <param name="skyJoint">Whether the joint's movement depends on absolute camera translation.</param>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void UnsupportedPresentationDoesNotBecomeNativeReady(bool meshFacing, bool skyJoint)
    {
        var token = TestContext.Current.CancellationToken;
        var source = Scene(meshFacing, skyJoint);
        var prepared = ModelPreviewPreparation.FromScene(source, 1, token);

        Assert.Same(source, prepared.SharedScene);
        Assert.False(NativeGlbAdmission.TryAdmit(source, 0, false, out var reason, token));
        Assert.False(string.IsNullOrWhiteSpace(reason));
        Assert.False(NativeModelThumbnailAdmission.TryAdmit(prepared, out var thumbnail, out _, out reason, token));
        Assert.Null(thumbnail);
        Assert.False(string.IsNullOrWhiteSpace(reason));
    }

    /// <summary>Portable geometry admission retains reflection policy for the separate Windows renderer's face-culling gate.</summary>
    /// <param name="rule">The explicit source culling interpretation, including the renderer's unsupported authored-front skin guarantee.</param>
    [Theory]
    [InlineData(SceneReflectedFaceRule.DrawnWinding)]
    [InlineData(SceneReflectedFaceRule.AuthoredFront)]
    public void PortableAdmissionDoesNotRewriteRendererFacePolicy(SceneReflectedFaceRule rule)
    {
        var token = TestContext.Current.CancellationToken;
        var source = Scene(faceRule: rule);
        var prepared = ModelPreviewPreparation.FromScene(source, 1, token);

        Assert.True(NativeGlbAdmission.TryAdmit(source, 0, false, out var reason, token), reason);
        Assert.Same(source.ReflectedFaces, prepared.SharedScene!.ReflectedFaces);
        Assert.Equal(rule, prepared.SharedScene.ReflectedFaces!.Rule);
        // Portable admission intentionally cannot claim NativeSceneMaterialAdmission's GPU/culling result.
        Assert.Throws<InvalidDataException>(() => prepared.GetExportGlb(token));
    }

    /// <summary>Unresolved source materials remain a preparation failure even after pre-facing validation replaces writer validation.</summary>
    [Fact]
    public void PreparedMaterialBoundaryRemainsExplicit()
    {
        var token = TestContext.Current.CancellationToken;
        var material = SceneMaterial.FromSource("unresolved", new SceneMaterialSource(Vector4.One, true,
            SceneLightingModel.Lambert, requiredPreparation: new("fixture.unresolved", "A source texture is unresolved.")));
        var source = Scene(material: material);

        Assert.Throws<InvalidDataException>(() => ModelPreviewPreparation.FromScene(source, 1, token));
        Assert.False(NativeGlbAdmission.TryAdmit(source, 0, false, out var reason, token));
        Assert.Contains("fixture.unresolved", reason, StringComparison.Ordinal);
    }

    /// <summary>Canceled preparation and admission do not invoke a compatibility producer or publish a replacement.</summary>
    [Fact]
    public void CancellationStopsTypedPreparationAndNativeAdmission()
    {
        var source = Scene();
        var canceled = new CancellationToken(canceled: true);
        var calls = 0;
        Assert.Throws<OperationCanceledException>(() => ModelPreviewPreparation.FromScene(source, 1, _ =>
        {
            calls++;
            return (new byte[] { 1 }, 1);
        }, canceled));
        Assert.Throws<OperationCanceledException>(() => NativeGlbAdmission.TryAdmit(source, 0, false, out _, canceled));
        Assert.Equal(0, calls);
    }

    /// <summary>Authors a typed joint contract directly, without asserting that an AWE game reader has established these rules.</summary>
    /// <param name="meshFacing">Whether to move typed facing onto the skinned placement, which remains unsupported.</param>
    /// <param name="skyJoint">Whether the joint uses camera-centered sky translation, which remains unsupported.</param>
    /// <param name="faceRule">Optional exact source culling rule.</param>
    /// <param name="material">An optional explicitly unresolved material for preparation-gate checks.</param>
    /// <returns>An immutable one-triangle fixture with a clearly unrelated mesh transform.</returns>
    private static ModelDocument Scene(bool meshFacing = false, bool skyJoint = false,
        SceneReflectedFaceRule? faceRule = null, SceneMaterial? material = null)
    {
        var facing = new SceneBillboard(SceneBillboardAim.CameraPlane, null, true, Vector3.Zero, Vector3.Zero,
            front: Vector3.UnitZ, up: Vector3.UnitY, roll: SceneBillboardRoll.Camera);
        var vertices = new[]
        {
            new SceneVertex(new(-1, -1, -2), Vector3.UnitZ, Vector4.One, Vector2.Zero),
            new SceneVertex(new(1, -1, -2), Vector3.UnitZ, Vector4.One, Vector2.Zero),
            new SceneVertex(new(0, 1, -2), Vector3.UnitZ, Vector4.One, Vector2.Zero)
        };
        return new("fixture", "typed joint admission", [new SceneDefinition("scene", [0, 2])],
            [new SceneNode("skeleton", Matrix4x4.Identity, [1]),
             new SceneNode("joint", Matrix4x4.CreateScale(2, 1, 1) * Matrix4x4.CreateTranslation(3, 0, 0),
                 presentation: skyJoint ? new(isSky: true) : null) { Billboard = meshFacing || skyJoint ? null : facing },
             new SceneNode("skin", Matrix4x4.CreateTranslation(100, 200, 300), meshIndex: 0, skinIndex: 0)
                 { Billboard = meshFacing ? facing : null }],
            [new SceneMesh("mesh", [new ScenePrimitive("triangle", vertices, [0, 1, 2], materialIndex: 0,
                skinInfluences: new(1, [0, 0, 0], [1, 1, 1]))])],
            materials: [material ?? new SceneMaterial("unlit", Vector4.One)],
            skins: [new SceneSkin("skin", [1], [Matrix4x4.Identity], 0)])
        {
            ReflectedFaces = faceRule is { } rule ? new(rule, SceneValueProvenance.Authored) : null
        };
    }
}
