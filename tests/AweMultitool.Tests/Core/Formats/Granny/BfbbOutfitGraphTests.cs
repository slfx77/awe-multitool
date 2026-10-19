// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Text.Json;
using AweMultitool.Core.Formats.Granny;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Composition;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks explicit outfit graph projection with actual shared scene validation and source-space deformation.</summary>
public sealed class BfbbOutfitGraphTests
{
    private static readonly int[] _expectedOriginalChildren = [2];
    private static readonly int[] _expectedOriginalRoots = [0];

    /// <summary>All retained scenes remain valid, with original names, metadata and explicitly disclosed dependency roots.</summary>
    /// <param name="rigid">Whether the outfit contributes a rigid attachment instead of a weighted mesh instance.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryComponentSceneRetainsItsIdentityAndDeclaresBaseDependencies(bool rigid)
    {
        var token = TestContext.Current.CancellationToken;
        var body = Source(false, false);
        var outfit = Source(true, rigid);
        var original = ModelSceneComposer.Compose("actor",
            [new ModelScenePlacement("base", body, Matrix4x4.Identity), new ModelScenePlacement("outfit", outfit, Matrix4x4.Identity)],
            SceneUnits.Unknown, cancellationToken: token).Document;

        var appearance = BfbbOutfitAppearance.Compose("actor", "explicit-outfit", body, outfit, token);

        SceneValidation.ValidateStructure(appearance, token);
        Assert.Equal(original.Scenes.Count, appearance.Scenes.Count);
        Assert.Equal(original.DefaultSceneIndex, appearance.DefaultSceneIndex);
        Assert.Equal(original.Scenes[0].RootNodeIndices, appearance.Scenes[0].RootNodeIndices);
        Assert.Equal(original.Scenes[0].ExtrasJson, appearance.Scenes[0].ExtrasJson);
        for (var index = 0; index < original.Scenes.Count; index++)
            Assert.Equal(original.Scenes[index].Name, appearance.Scenes[index].Name);
        using var metadata = JsonDocument.Parse(appearance.Scenes[2].ExtrasJson!);
        var projection = metadata.RootElement.GetProperty("aweBfbbSceneDependencies");
        Assert.Equal("outfit", metadata.RootElement.GetProperty("authoredLabel").GetString());
        Assert.Equal("explicit-base-rig-dependency-projection", projection.GetProperty("policy").GetString());
        Assert.Equal(original.Scenes[2].RootNodeIndices,
            projection.GetProperty("originalRoots").EnumerateArray().Select(static root => root.GetInt32()));
        Assert.Equal(original.Scenes[1].RootNodeIndices,
            projection.GetProperty("addedRoots").EnumerateArray().Select(static root => root.GetInt32()));
        Assert.Equal(rigid, projection.GetProperty("rigidAttachmentsReparented").GetBoolean());
        Assert.Equal(original.Scenes[2].RootNodeIndices.Concat(original.Scenes[1].RootNodeIndices),
            appearance.Scenes[2].RootNodeIndices);
        var evaluator = ScenePoseEvaluator.CreateSourceSpace(appearance, token);
        for (var scene = 0; scene < appearance.Scenes.Count; scene++)
        {
            var workspace = evaluator.CreateWorkspace(scene, token);
            evaluator.EvaluateRest(workspace, token);
        }
        Assert.Equal("{\"authoredLabel\":\"outfit\"}", outfit.Scenes[0].ExtrasJson);
        Assert.Equal(_expectedOriginalChildren, outfit.Nodes[1].Children);
        Assert.Equal(_expectedOriginalChildren, body.Nodes[1].Children);
    }

    /// <summary>Rigid rest and animated vertices use the original outfit inverse times the selected base world.</summary>
    [Fact]
    public void RigidOutfitKeepsSourceInverseAndFollowsBaseAnimation()
    {
        var token = TestContext.Current.CancellationToken;
        var body = Source(false, false);
        var outfit = Source(true, true);

        var appearance = BfbbOutfitAppearance.Compose("actor", "explicit-rigid", body, outfit, token);

        Assert.Equal(outfit.Skins[0].InverseBindMatrices, appearance.Skins[1].InverseBindMatrices);
        Assert.Equal(appearance.Skins[0].JointNodeIndices, appearance.Skins[1].JointNodeIndices);
        var rigidIndex = Enumerable.Range(0, appearance.Nodes.Count).Single(index => appearance.Nodes[index].RigidSkinBinding is not null);
        var joint = appearance.Skins[1].JointNodeIndices[0];
        Assert.Contains(rigidIndex, appearance.Nodes[joint].Children);
        Assert.Equal(new SceneRigidSkinBinding(1, 0), appearance.Nodes[rigidIndex].RigidSkinBinding);
        Assert.Equal(outfit.Nodes[2].ExtrasJson, appearance.Nodes[rigidIndex].ExtrasJson);
        var evaluator = ScenePoseEvaluator.CreateSourceSpace(appearance, token);
        var workspace = evaluator.CreateWorkspace(appearance.DefaultSceneIndex, token);
        var instance = Enumerable.Range(0, workspace.Instances.Count).Single(index => workspace.Instances[index].MeshIndex == 1);
        evaluator.EvaluateRest(workspace, token);
        Assert.Equal(new Vector3(10, 21, 30), workspace.GetWorldPositions(instance).Span[0]);
        evaluator.EvaluateClip(workspace, 0, .5f, token);
        Assert.Equal(new Vector3(12, 21, 30), workspace.GetWorldPositions(instance).Span[0]);
        using var baseMetadata = JsonDocument.Parse(appearance.Scenes[1].ExtrasJson!);
        Assert.Equal("base", baseMetadata.RootElement.GetProperty("authoredLabel").GetString());
        Assert.True(baseMetadata.RootElement.GetProperty("aweBfbbSceneDependencies")
            .GetProperty("rigidAttachmentsReparented").GetBoolean());
    }

    /// <summary>Changing parent edges never flattens the original complete transform form or independent node declarations.</summary>
    /// <param name="form">The source node constructor whose representation must survive the child-list replacement.</param>
    [Theory]
    [InlineData("granny")]
    [InlineData("trs")]
    [InlineData("linear")]
    [InlineData("matrix")]
    public void ChangedParentsRetainAllAuthoredTransformFormsAndFields(string form)
    {
        var body = Source(false, false, form, role: SceneNodeRole.Joint);
        var outfit = Source(true, true, form, role: SceneNodeRole.Joint);

        var appearance = BfbbOutfitAppearance.Compose("actor", "explicit-rigid", body, outfit,
            TestContext.Current.CancellationToken);

        var original = body.Nodes[1];
        var actual = appearance.Nodes[appearance.Skins[0].JointNodeIndices[0]];
        Assert.Equal(SceneNodeRole.Joint, original.Role);
        Assert.Equal(original.LocalTransform, actual.LocalTransform);
        Assert.Equal(original.Granny2Transform, actual.Granny2Transform);
        Assert.Equal(original.LocalTrs, actual.LocalTrs);
        Assert.Equal(original.LocalLinearTrs, actual.LocalLinearTrs);
        Assert.Equal(original.Name, actual.Name);
        Assert.Equal(original.ExtrasJson, actual.ExtrasJson);
        Assert.Equal(original.Visible, actual.Visible);
        Assert.Equal(original.Role, actual.Role);
        Assert.Equal(original.WorldComposition, actual.WorldComposition);
        Assert.Same(original.RestPoseProvenance, actual.RestPoseProvenance);
        Assert.Same(original.Presentation, actual.Presentation);
        Assert.Same(original.Billboard, actual.Billboard);
        Assert.Equal(original.RigidSkinBinding, actual.RigidSkinBinding);
        Assert.Equal(original.MeshIndex, actual.MeshIndex);
        Assert.Equal(original.SkinIndex, actual.SkinIndex);
        Assert.Equal(original.CameraIndex, actual.CameraIndex);
        Assert.Equal(original.MorphWeights, actual.MorphWeights);
        Assert.Equal(2, actual.Children.Count);
        Assert.Single(original.Children);
    }

    /// <summary>Unsupported inherited visibility and presentation refuse without mutating either original graph.</summary>
    /// <param name="restriction">The exact original or destination ancestor behavior that cannot safely move.</param>
    [Theory]
    [InlineData("hidden-outfit")]
    [InlineData("hidden-base")]
    [InlineData("presentation")]
    [InlineData("visibility-animation")]
    [InlineData("layer")]
    public void InheritedBehaviorThatCannotBePreservedRefusesExplicitly(string restriction)
    {
        var body = Source(false, false, restriction: restriction);
        var outfit = Source(true, true, restriction: restriction);

        var error = Assert.Throws<NotSupportedException>(() => BfbbOutfitAppearance.Compose("actor", "explicit-rigid",
            body, outfit, TestContext.Current.CancellationToken));

        Assert.Contains("cannot preserve", error.Message);
        Assert.Equal(_expectedOriginalChildren, body.Nodes[1].Children);
        Assert.Equal(_expectedOriginalChildren, outfit.Nodes[1].Children);
        Assert.Equal(_expectedOriginalRoots, outfit.Scenes[0].RootNodeIndices);
    }

    /// <summary>Cancellation occurs before graph copies and preserves the exact owning job token.</summary>
    [Fact]
    public void GraphRepairPreservesCancellationToken()
    {
        var body = Source(false, false);
        var outfit = Source(true, true);
        var composed = ModelSceneComposer.Compose("actor",
            [new ModelScenePlacement("base", body, Matrix4x4.Identity), new ModelScenePlacement("outfit", outfit, Matrix4x4.Identity)],
            SceneUnits.Unknown, cancellationToken: TestContext.Current.CancellationToken);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.Cancel();

        var error = Assert.Throws<OperationCanceledException>(() => BfbbOutfitGraph.Repair(composed.Document,
            composed.Placements[0], composed.Placements[1], [composed.Placements[0].NodeOffset + 1], cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
    }

    /// <summary>Builds the reader's ordinary untyped rig, with optional typed roles for metadata-preservation checks.</summary>
    private static ModelDocument Source(bool outfit, bool rigid, string form = "granny", string? restriction = null,
        SceneNodeRole? role = null)
    {
        var frame = new SceneGranny2Frame(new SceneGrannySrt(new Vector3(outfit ? 7 : 2, 0, 0),
            Quaternion.Identity, Matrix4x4.Identity), SceneGranny2TransformComponents.Translation, SceneGranny2Precision.Pc24);
        var root = new SceneNode("placement", Matrix4x4.CreateTranslation(outfit ? 100 : 10, 20, 30), [1],
            presentation: outfit && restriction == "presentation" ? new SceneNodePresentation(isSky: true) : null)
        {
            Visible = !((outfit && restriction == "hidden-outfit") || (!outfit && restriction == "hidden-base"))
        };
        var mesh = new SceneNode("mesh", Matrix4x4.Identity, meshIndex: 0, skinIndex: rigid ? null : 0,
            extrasJson: "{\"originalRigidNode\":2}")
        { RigidSkinBinding = rigid ? new SceneRigidSkinBinding(0, 0) : null };
        var influences = rigid ? null : SceneSkinInfluences.FromGranny2FourWeightSse(
            [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], [255, 0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0]);
        var primitive = new ScenePrimitive("triangle",
            [new SceneVertex(new Vector3(1, 1, 0), Vector3.UnitZ, Vector4.One, Vector2.Zero),
                new SceneVertex(new Vector3(2, 1, 0), Vector3.UnitZ, Vector4.One, Vector2.UnitX),
                new SceneVertex(new Vector3(1, 2, 0), Vector3.UnitZ, Vector4.One, Vector2.UnitY)],
            [0, 1, 2], 0, skinInfluences: influences);
        var bone = Bone(frame, form, role);
        var skin = new SceneSkin("source-palette", [1], [Matrix4x4.CreateTranslation(outfit ? -3 : -2, 0, 0)], 1,
            "{\"aweJointNames\":[\"root\"]}");
        var clips = new List<SceneAnimation>();
        if (!outfit && form == "granny")
        {
            var curve = new SceneGranny2SrtCurve(frame.Transform,
                new SceneGrannyCurve(0, 3, [0], [4, 0, 0]), null, null, SceneGranny2Precision.Pc24,
                SceneGranny2Precision.Pc53, TestContext.Current.CancellationToken);
            ScenePropertyTrack[] visibility = restriction == "visibility-animation"
                ? [new ScenePropertyTrack(new ScenePropertyTarget(ScenePropertyKind.NodeVisibility, 0),
                    new SceneCurve(1, [0, 1], [1, 0], SceneInterpolation.Step))] : [];
            clips.Add(new SceneAnimation("base-idle", [], matrixTracks: [new SceneMatrixTrack(1, curve)],
                durationSeconds: 1, propertyTracks: visibility));
        }
        SceneLayerSet[] layers = outfit && restriction == "layer"
            ? [new SceneLayerSet("authored", "Clothing", [0], true, "fixture")] : [];
        return new ModelDocument("Granny2", outfit ? "outfit" : "base",
            [new SceneDefinition(outfit ? "source-outfit" : "source-base", [0],
                outfit ? "{\"authoredLabel\":\"outfit\"}" : "{\"authoredLabel\":\"base\"}")],
            [root, bone, mesh], [new SceneMesh("mesh", [primitive])], [new SceneMaterial("material", Vector4.One)],
            animations: clips, sourceIdentity: outfit ? "outfit-source" : "base-source", skins: [skin],
            units: SceneUnits.Unknown, layerSets: layers);
    }

    /// <summary>Retains each transform vocabulary in a changed parent without deriving it from a decomposed matrix.</summary>
    private static SceneNode Bone(SceneGranny2Frame frame, string form, SceneNodeRole? role)
    {
        var provenance = new SceneRestPoseProvenance(SceneValueProvenance.Authored, evidence: "Independent fixture frame");
        var presentation = new SceneNodePresentation();
        if (form == "granny")
            return new SceneNode("root", frame, [2], extrasJson: "{\"authoredBone\":1}", presentation: presentation)
            { Role = role, RestPoseProvenance = provenance };
        if (form == "trs")
            return new SceneNode("root", new SceneTrs(frame.Transform.Translation, Quaternion.Identity, Vector3.One),
                [2], extrasJson: "{\"authoredBone\":1}", presentation: presentation)
            { Role = role, RestPoseProvenance = provenance };
        if (form == "linear")
            return new SceneNode("root", new SceneLinearTrs(frame.Transform.Translation, Matrix4x4.Identity, Vector3.One),
                [2], extrasJson: "{\"authoredBone\":1}", presentation: presentation)
            { Role = role, RestPoseProvenance = provenance };
        return new SceneNode("root", Matrix4x4.CreateTranslation(frame.Transform.Translation),
            [2], extrasJson: "{\"authoredBone\":1}", presentation: presentation)
        { Role = role, RestPoseProvenance = provenance };
    }
}
