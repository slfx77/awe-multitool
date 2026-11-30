// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks original-qualified face/torso framing through exact authored joints and retained outfit composition.</summary>
public sealed class BfbbPortraitBindingTests
{
    private const string Digest = "27fccfd74e8c26097cf6c3b9a87bc06108760a1de6f9c3ddfe47823b99b3bf65";
    // Independent fixture transcription from the retained original metadata dump, not production profile reflection.
    private static readonly (string Name, int Parent)[] Joints =
    [
        ("Bip01", -1),
        ("Bip01 Pelvis", 0),
        ("Bip01 Spine", 1),
        ("Bip01 R Clavicle", 2),
        ("Bip01 R UpperArm", 3),
        ("Bip01 R Forearm", 4),
        ("Bip01 R Hand", 5),
        ("Bip01 R Finger3", 6),
        ("Bip01 R Finger31", 7),
        ("Dummy10", 8),
        ("Bip01 R Finger2", 6),
        ("Bip01 R Finger21", 10),
        ("Dummy08", 11),
        ("Bip01 R Finger1", 6),
        ("Bip01 R Finger11", 13),
        ("Dummy06", 14),
        ("Bip01 R Finger0", 6),
        ("Bip01 R Finger01", 16),
        ("Dummy01", 17),
        ("Bip01 Neck", 2),
        ("Bip01 L Clavicle", 19),
        ("Bip01 L UpperArm", 20),
        ("Bip01 L Forearm", 21),
        ("Bip01 L Hand", 22),
        ("Bip01 L Finger3", 23),
        ("Bip01 L Finger31", 24),
        ("Dummy11", 25),
        ("Bip01 L Finger2", 23),
        ("Bip01 L Finger21", 27),
        ("Dummy09", 28),
        ("Bip01 L Finger1", 23),
        ("Bip01 L Finger11", 30),
        ("Dummy07", 31),
        ("Bip01 L Finger0", 23),
        ("Bip01 L Finger01", 33),
        ("Dummy02", 34),
        ("Bip01 Head", 19),
        ("Hat", 36),
        ("Bip01 Ponytail1Nub", 37),
        ("Box09", 36),
        ("Box08", 36),
        ("Box07", 36),
        ("Box02", 36),
        ("Box01", 36),
        ("Box05", 36),
        ("Dummy05", 36),
        ("Bip01 R Thigh", 2),
        ("Bip01 R Calf", 46),
        ("Bip01 R Foot", 47),
        ("Bip01 R Toe0", 48),
        ("Bip01 R Toe01", 49),
        ("Dummy03", 50),
        ("Bip01 L Thigh", 2),
        ("Bip01 L Calf", 52),
        ("Bip01 L Foot", 53),
        ("Bip01 L Toe0", 54),
        ("Bip01 L Toe01", 55),
        ("Dummy04", 56),
        ("Bip01 Footsteps", 0)
    ];

    /// <summary>Authored names resolve independently of palette order; unrelated bytes do not acquire this crop.</summary>
    [Fact]
    public void ExactSourceAndReorderedAuthoredPaletteSelectFaceAndTorso()
    {
        var token = TestContext.Current.CancellationToken;
        int[] expected = [2, 19, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45];
        Assert.Equal(expected, BfbbPortraitBinding.ResolveNodes(Source(), token));
        Assert.Equal(expected, BfbbPortraitBinding.ResolveNodes(Source(reverse: true), token));
        Assert.Null(BfbbPortraitBinding.ResolveNodes(Source(digest: new string('0', 64)), token));
        Assert.Equal("Models.Thumbnail.CharacterFraming", ModelPortraitBinding.FramingCaption(Source(), false, token));
        Assert.Null(ModelPortraitBinding.TryCreate(Source(), token));
    }

    /// <summary>Real composition offsets and outfit retargeting preserve both meshes and the measured base palette.</summary>
    [Fact]
    public void CompositionRetainsCompleteAppearanceAndOriginalJointIdentities()
    {
        var token = TestContext.Current.CancellationToken;
        var body = Source();
        var outfit = Source(reverse: true, digest: new string('1', 64), outfit: true);
        var composed = BfbbOutfitAppearance.Compose("actor", "selected-outfit", body, outfit, token);
        var nodes = Assert.IsType<int[]>(BfbbPortraitBinding.ResolveNodes(composed, token));
        Assert.Equal(2, composed.Meshes.Count);
        Assert.Equal(2, composed.Skins.Count);
        Assert.Equal(12, nodes.Length);
        Assert.Equal(composed.Skins[0].JointNodeIndices[2], nodes[0]);
        Assert.Equal(composed.Skins[0].JointNodeIndices[36], nodes[2]);
        Assert.Equal(composed.Skins[0].JointNodeIndices.Reverse(), composed.Skins[1].JointNodeIndices);
        Assert.Equal(60, body.Nodes.Count);
        Assert.Single(body.Meshes);
        AssertPose(composed);
    }

    /// <summary>Changed original names or authored parentage cannot silently produce a different camera crop.</summary>
    [Theory]
    [InlineData("name")]
    [InlineData("parent")]
    public void QualifiedMalformedRigRefuses(string problem)
    {
        var scene = Source(problem: problem);
        Assert.Throws<InvalidDataException>(() => BfbbPortraitBinding.ResolveNodes(scene, TestContext.Current.CancellationToken));
    }

    /// <summary>Retained outer provenance cannot conceal invalid base ranges or an outfit driven by independent joints.</summary>
    [Theory]
    [InlineData("range")]
    [InlineData("range-type")]
    [InlineData("outfit")]
    public void MalformedComposedMappingRefuses(string problem)
    {
        var token = TestContext.Current.CancellationToken;
        var scene = BfbbOutfitAppearance.Compose("actor", "selected-outfit", Source(),
            Source(reverse: true, digest: new string('1', 64), outfit: true), token);
        var extras = JsonNode.Parse(scene.ExtrasJson!)!.AsObject();
        var skins = scene.Skins.ToArray();
        if (problem == "outfit")
        {
            var old = skins[1];
            skins[1] = new SceneSkin(old.Name, Enumerable.Range(60, 59), old.InverseBindMatrices,
                old.SkeletonRootNodeIndex, old.ExtrasJson)
            { BindMode = old.BindMode };
        }
        else
        {
            var ranges = extras["multitoolComposition"]!["placements"]![0]!["ranges"]!;
            ranges["skins"] = problem == "range" ? new JsonArray(2, 1) : new JsonArray("zero", 1);
        }
        var malformed = Copy(scene, extras.ToJsonString(), skins);
        Assert.NotNull(ModelSourceFacing.Resolve(malformed));
        Assert.Throws<InvalidDataException>(() => BfbbPortraitBinding.ResolveNodes(malformed, token));
    }

    /// <summary>Positive posed influences determine the crop, while all limbs and full depth remain in the render scene.</summary>
    [Fact]
    public void PosedBoundsRetainFaceAndTorsoWithoutRemovingLegs()
    {
        AssertPose(Source());
    }

    /// <summary>Cancellation retains its original token before any hierarchy work.</summary>
    [Fact]
    public void CancellationPreservesToken()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.Cancel();
        var error = Assert.Throws<OperationCanceledException>(() => BfbbPortraitBinding.ResolveNodes(Source(), cancellation.Token));
        Assert.Equal(cancellation.Token, error.CancellationToken);
    }

    /// <summary>Also used by the existing original retained-source test at t0/t1, without an additional source load.</summary>
    internal static void AssertPose(ModelDocument scene)
    {
        var token = TestContext.Current.CancellationToken;
        var nodes = Assert.IsType<int[]>(BfbbPortraitBinding.ResolveNodes(scene, token));
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, 16L * 1024 * 1024, token);
        Bounds3? previous = null;
        foreach (var time in new[] { 0f, 1f })
        {
            evaluator.EvaluateClip(pose, 0, time, token);
            var measured = BfbbPortraitBinding.MeasureFrame(pose, nodes, token);
            var full = new ScenePresentationWorkspace(scene, pose.SceneIndex, token).MeasurePreviewBounds(pose, token)!;
            var camera = PortraitFraming.Create(full, measured.Facing, measured.Up, 1, .01, measured.Region,
                PortraitFramingOrientation.CharacterFacingRight);
            var whole = PortraitFraming.Create(full, measured.Facing, measured.Up, 1, .01,
                orientation: PortraitFramingOrientation.CharacterFacingRight);
            Assert.True(camera.Lens.VerticalExtent < whole.Lens.VerticalExtent);
            Assert.Equal(Vector3.UnitZ, measured.Facing);
            Assert.Equal(Vector3.UnitY, measured.Up);
            var outside = false;
            var selected = 0;
            for (var instanceIndex = 0; instanceIndex < pose.Instances.Count; instanceIndex++)
            {
                var instance = pose.Instances[instanceIndex];
                var primitive = scene.Meshes[instance.MeshIndex].Primitives[instance.PrimitiveIndex];
                var skin = scene.Skins[instance.SkinIndex!.Value];
                var weights = primitive.SkinInfluences!;
                var positions = pose.GetWorldPositions(instanceIndex).ToArray();
                foreach (var vertex in primitive.Indices)
                {
                    var clip = Vector4.Transform(new Vector4(positions[vertex], 1), camera.ViewProjection);
                    Assert.InRange(clip.Z, -.00001f, 1.00001f);
                    var extent = MathF.Max(MathF.Abs(clip.X), MathF.Abs(clip.Y));
                    outside |= extent > 1;
                    var offset = vertex * weights.InfluencesPerVertex;
                    for (var slot = 0; slot < weights.InfluencesPerVertex; slot++)
                    {
                        if (weights.Weights[offset + slot] <= 0 ||
                            !nodes.Contains(skin.JointNodeIndices[weights.JointIndices[offset + slot]])) continue;
                        Assert.InRange(extent, 0, 1);
                        selected++;
                        break;
                    }
                }
                Assert.Equal(positions, pose.GetWorldPositions(instanceIndex).ToArray());
            }
            Assert.True(selected > 0);
            Assert.True(outside, "The complete lower limbs must remain outside the closer crop.");
            if (previous is not null)
                Assert.NotEqual((previous.Minimum, previous.Maximum),
                    (measured.Region.HeadAndShouldersBounds.Minimum, measured.Region.HeadAndShouldersBounds.Maximum));
            previous = measured.Region.HeadAndShouldersBounds;
        }
    }

    /// <summary>Constructs synthetic geometry with independently named real hierarchy rows and no game payload bytes.</summary>
    private static ModelDocument Source(bool reverse = false, string digest = Digest, string? problem = null, bool outfit = false)
    {
        var parents = Joints.Select(static joint => joint.Parent).ToArray();
        if (problem == "parent") parents[36] = 2;
        var nodes = Enumerable.Range(0, 59).Select(index => new SceneNode("arbitrary label", Matrix4x4.Identity,
            Enumerable.Range(0, 59).Where(child => parents[child] == index))).ToList();
        nodes.Add(new SceneNode("mesh", Matrix4x4.Identity, meshIndex: 0, skinIndex: 0));
        var order = Enumerable.Range(0, 59).ToArray();
        if (reverse) Array.Reverse(order);
        var names = new JsonArray();
        foreach (var index in order) names.Add(JsonValue.Create(problem == "name" && index == 36 ? "changed" : Joints[index].Name));
        var skin = new SceneSkin("palette", order, Enumerable.Repeat(Matrix4x4.Identity, 59), 0,
            new JsonObject { ["aweJointNames"] = names }.ToJsonString());
        Vector3[] points = [new(-10, 60, -1), new(10, 60, 1), new(0, 100, 0),
            new(-10, 35, -1), new(10, 35, 1), new(0, 55, 0),
            new(-5, 0, -1), new(5, 0, 1), new(0, 10, 0)];
        var joints = new int[36];
        var weights = new byte[36];
        for (var vertex = 0; vertex < 9; vertex++)
        {
            joints[vertex * 4] = Array.IndexOf(order, vertex < 3 ? 36 : vertex < 6 ? 2 : 48);
            weights[vertex * 4] = 255;
        }
        var influences = new SceneSkinInfluences(4, joints, weights.Select(static weight => weight / 255f));
        var primitive = new ScenePrimitive("complete", points.Select(position => new SceneVertex(position,
            Vector3.UnitZ, Vector4.One, Vector2.Zero)), Enumerable.Range(0, 9), skinInfluences: influences);
        SceneAnimation[] animations = outfit ? [] : [new SceneAnimation("idle", [], matrixTracks:
            [new SceneMatrixTrack(36, [0f, 1f], [Matrix4x4.Identity, Matrix4x4.CreateTranslation(3, 5, 0)],
                SceneMatrixInterpolation.LinearClamped)], durationSeconds: 1)];
        return new ModelDocument("Granny2", "original", [new SceneDefinition("main", [0, 59])], nodes,
            [new SceneMesh("complete", [primitive])], animations: animations, sourceIdentity: digest, skins: [skin],
            sourceBasis: new SceneSourceBasis(Vector3.UnitY, Vector3.UnitZ, SceneHandedness.RightHanded,
                normalizedByReader: true), units: SceneUnits.Unknown)
        { SourceProvenance = new SceneSourceProvenance("same-label", digest) };
    }

    /// <summary>Changes only the deliberately malformed metadata/skin while retaining composition identity and arrays.</summary>
    private static ModelDocument Copy(ModelDocument source, string extras, SceneSkin[] skins) =>
        new(source.SourceFormat, source.Name, source.Scenes, source.Nodes, source.Meshes, source.Materials, source.Images,
            source.Samplers, source.Animations, source.DefaultSceneIndex, source.SourceIdentity, extras, skins,
            source.Diagnostics, source.Units, source.SourceBasis, source.NativeStates, source.LayerSets, source.Palettes, source.Cameras)
        { SourceProvenance = source.SourceProvenance };
}
