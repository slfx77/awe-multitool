using System.Numerics;
using System.Text.Json;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks authored facial anchors and posed portrait regions for the two verified Granny actor models.</summary>
public sealed class GrnPortraitBindingTests(TestPaths paths)
{
    /// <summary>Both source identities dispatch the same complete authored head and shoulder region.</summary>
    /// <param name="sourceFormat">The exact legacy or registered Granny 1 reader identity.</param>
    [Theory]
    [InlineData("Granny1")]
    [InlineData("awt.grn")]
    public void LegacyAndRegisteredIdentitiesRetainAuthoredRegion(string sourceFormat)
    {
        var scene = AuthoredRegionScene(sourceFormat);
        var binding = Assert.IsType<GrnPortraitBinding>(GrnPortraitBinding.TryCreate(scene));
        var dispatched = Assert.IsType<PortraitAnatomyBinding>(ModelPortraitBinding.TryCreate(scene, TestContext.Current.CancellationToken));
        Assert.Equal(Enumerable.Range(1, 10), binding.RegionNodeIndices);
        Assert.Equal(binding.RegionNodeIndices, dispatched.RegionNodeIndices);
    }

    /// <summary>Other identities cannot gain Granny 1 anatomy merely by carrying familiar authored names.</summary>
    /// <param name="sourceFormat">An unknown, differently cased or other-family identity.</param>
    [Theory]
    [InlineData("unknown")]
    [InlineData("AWT.GRN")]
    [InlineData("awt.gr2")]
    [InlineData("awt.bfbb.appearance")]
    public void OtherSourceFormatsDoNotAuthorizeAuthoredRegion(string sourceFormat)
    {
        var scene = AuthoredRegionScene(sourceFormat);
        Assert.Null(GrnPortraitBinding.TryCreate(scene));
        Assert.Null(ModelPortraitBinding.TryCreate(scene, TestContext.Current.CancellationToken));
    }

    /// <summary>The registered alias does not bypass the existing authored ancestry requirements.</summary>
    /// <param name="sourceFormat">The exact legacy or registered Granny 1 reader identity.</param>
    [Theory]
    [InlineData("Granny1")]
    [InlineData("awt.grn")]
    public void RecognizedIdentitiesStillRejectContradictoryAncestry(string sourceFormat)
    {
        var scene = AuthoredRegionScene(sourceFormat, misplacedEye: true);
        Assert.Throws<InvalidDataException>(() => GrnPortraitBinding.TryCreate(scene));
        Assert.Throws<InvalidDataException>(() => ModelPortraitBinding.TryCreate(scene, TestContext.Current.CancellationToken));
    }

    /// <summary>Source anatomy determines the face center and front even though the two models face different source axes.</summary>
    /// <param name="actor">The exact known model and idle prefix.</param>
    [CorpusTheory]
    [InlineData("jimmy")]
    [InlineData("cindy")]
    public void AuthoredFaceAndShouldersFollowTheEvaluatedPose(string actor)
    {
        var model = Load(actor);
        var scene = Normalize(model);
        var binding = Assert.IsType<GrnPortraitBinding>(GrnPortraitBinding.TryCreate(model, scene));
        var directBinding = Assert.IsType<GrnPortraitBinding>(GrnPortraitBinding.TryCreate(scene));
        Assert.Equal(binding.RegionNodeIndices, directBinding.RegionNodeIndices);
        var skin = Assert.Single(model.Skins);
        Assert.NotNull(skin.JointNames);
        using var metadata = JsonDocument.Parse(Assert.IsType<string>(scene.Skins[0].ExtrasJson));
        Assert.Equal(skin.JointNames, metadata.RootElement.GetProperty("aweJointNames")
            .EnumerateArray().Select(value => value.GetString()));
        var nodes = skin.JointNames.Select((name, index) => (Name: name, Node: skin.JointNodeIndices[index]))
            .ToDictionary(item => item.Name, item => item.Node, StringComparer.Ordinal);
        foreach (var name in new[] { "Bip01 Head", "Bip01 Neck", "Bip01 L UpperArm", "Bip01 R UpperArm" })
            Assert.Contains(nodes[name], binding.RegionNodeIndices);
        foreach (var name in new[] { "Bip01 Spine", "Bip01 L Thigh", "Bip01 R Thigh", "Bip01 L Forearm", "Bip01 R Forearm" })
            Assert.DoesNotContain(nodes[name], binding.RegionNodeIndices);
        foreach (var name in nodes.Keys.Where(name => name.StartsWith("hair", StringComparison.Ordinal) ||
                     name.StartsWith("Bip01 Ponytail", StringComparison.Ordinal)))
            Assert.DoesNotContain(nodes[name], binding.RegionNodeIndices);

        var token = TestContext.Current.CancellationToken;
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, 8 * 1024 * 1024, token);
        evaluator.EvaluateRest(pose, token);
        var rest = binding.MeasureFrame(pose, token);
        // These directions are measured from each source's named facial features, then converted by its Y-up root.
        var sourceFacing = actor == "jimmy" ? -Vector3.UnitY : Vector3.UnitX;
        var expectedFacing = Vector3.TransformNormal(sourceFacing, Matrix4x4.CreateRotationX(-MathF.PI / 2));
        Assert.True(Vector3.Dot(rest.Facing, expectedFacing) > 0.99f);
        var duration = Assert.IsType<float>(Assert.Single(scene.Animations).DurationSeconds);
        foreach (var time in new[] { 0f, duration * 0.25f })
        {
            evaluator.EvaluateClip(pose, 0, time, token);
            var frame = binding.MeasureFrame(pose, token);
            var directFrame = directBinding.MeasureFrame(pose, token);
            Assert.Equal(frame.Region.FaceAnchor, directFrame.Region.FaceAnchor);
            Assert.Equal(frame.Region.HeadAndShouldersBounds.Minimum, directFrame.Region.HeadAndShouldersBounds.Minimum);
            Assert.Equal(frame.Region.HeadAndShouldersBounds.Maximum, directFrame.Region.HeadAndShouldersBounds.Maximum);
            Assert.Equal(frame.Facing, directFrame.Facing);
            Assert.Equal(frame.Up, directFrame.Up);
            AssertFaceCropRetainsGeometry(pose, binding, frame);
            var world = pose.WorldMatrices.Span;
            var expectedAnchor = (world[nodes["left-eyelid01"]].Translation * 0.5f +
                                  world[nodes["right-eyelid"]].Translation * 0.5f) * 0.5f +
                                 (world[nodes["upper-lip"]].Translation * 0.5f +
                                  world[nodes["lower-lip"]].Translation * 0.5f) * 0.5f;
            Assert.Equal(expectedAnchor, frame.Region.FaceAnchor);
            Assert.NotEqual(world[nodes["Bip01 Head"]].Translation, frame.Region.FaceAnchor);
            Assert.InRange(frame.Facing.LengthSquared(), 0.9999f, 1.0001f);
            Assert.InRange(frame.Up.LengthSquared(), 0.9999f, 1.0001f);
            Assert.InRange(MathF.Abs(Vector3.Dot(frame.Facing, frame.Up)), 0, 0.0001f);
            Assert.True(Vector3.Dot(frame.Facing, frame.Region.FaceAnchor - world[nodes["Bip01 Head"]].Translation) > 0);
            var bounds = frame.Region.HeadAndShouldersBounds;
            Assert.True(bounds.Maximum.X > bounds.Minimum.X && bounds.Maximum.Y > bounds.Minimum.Y &&
                        bounds.Maximum.Z > bounds.Minimum.Z);
            var allPositions = Enumerable.Range(0, pose.Instances.Count)
                .SelectMany(index => pose.GetWorldPositions(index).ToArray()).ToArray();
            var fullHeight = allPositions.Max(position => position.Y) - allPositions.Min(position => position.Y);
            Assert.True(bounds.Maximum.Y - bounds.Minimum.Y < fullHeight,
                "The semantic portrait region must exclude the actor's lower body.");
        }
    }

    /// <summary>A binding cannot consume another scene's identical indices, and cancellation prevents measurement.</summary>
    /// <param name="actor">The exact known model and idle prefix.</param>
    [CorpusTheory]
    [InlineData("jimmy")]
    [InlineData("cindy")]
    public void BindingRejectsForeignPosesAndHonorsCancellation(string actor)
    {
        var model = Load(actor);
        var scene = Normalize(model);
        var binding = Assert.IsType<GrnPortraitBinding>(GrnPortraitBinding.TryCreate(model, scene));
        var token = TestContext.Current.CancellationToken;
        var foreign = new ScenePoseEvaluator(Normalize(model), token);
        var foreignPose = foreign.CreateWorkspace(0, token);
        foreign.EvaluateRest(foreignPose, token);
        Assert.Throws<ArgumentException>(() => binding.MeasureFrame(foreignPose, token));
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(0, token);
        evaluator.EvaluateClip(pose, 0, 0, token);
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.Throws<OperationCanceledException>(() => binding.MeasureFrame(pose, canceled.Token));
        var before = binding.MeasureFrame(pose, token);
        evaluator.EvaluateClip(pose, 0, 1, token);
        evaluator.EvaluateClip(pose, 0, 0, token);
        var after = binding.MeasureFrame(pose, token);
        Assert.Equal(before.Region.FaceAnchor, after.Region.FaceAnchor);
        Assert.Equal(before.Region.HeadAndShouldersBounds.Minimum, after.Region.HeadAndShouldersBounds.Minimum);
        Assert.Equal(before.Region.HeadAndShouldersBounds.Maximum, after.Region.HeadAndShouldersBounds.Maximum);
        Assert.Equal(before.Facing, after.Facing);
        Assert.Equal(before.Up, after.Up);
    }

    /// <summary>Absent anatomy falls back explicitly while contradictory authored metadata is rejected.</summary>
    /// <param name="actor">The exact known model and idle prefix.</param>
    [CorpusTheory]
    [InlineData("jimmy")]
    [InlineData("cindy")]
    public void MissingAndAmbiguousNamesNeverInventAnatomy(string actor)
    {
        var model = Load(actor);
        var scene = Normalize(model);
        var skin = Assert.Single(model.Skins);
        Assert.NotNull(skin.JointNames);
        ReplaceNames(model, null);
        Assert.Null(GrnPortraitBinding.TryCreate(model, scene));
        ReplaceNames(model, skin.JointNames.Select(name => name == "Bip01 Head" ? "unidentified" : name).ToArray());
        Assert.Null(GrnPortraitBinding.TryCreate(model, scene));
        var ambiguous = skin.JointNames.ToArray();
        ambiguous[0] = ambiguous[1];
        ReplaceNames(model, ambiguous);
        Assert.Throws<InvalidDataException>(() => GrnPortraitBinding.TryCreate(model, scene));
    }

    /// <summary>Builds only the documented authored-name and ancestry contract, without claiming posed geometry coverage.</summary>
    /// <param name="sourceFormat">The exact source identity to exercise.</param>
    /// <param name="misplacedEye">Moves one eye outside the head subtree while retaining a valid forest.</param>
    /// <returns>A geometry-free anatomy-dispatch fixture; real posed crop coverage remains in the existing corpus tests.</returns>
    private static ModelDocument AuthoredRegionScene(string sourceFormat, bool misplacedEye = false)
    {
        const string names = """
            {"aweJointNames":["Bip01 Spine","Bip01 Neck","Bip01 Head","left-eyelid01","right-eyelid",
            "upper-lip","lower-lip","Bip01 L Clavicle","Bip01 R Clavicle","Bip01 L UpperArm","Bip01 R UpperArm"]}
            """;
        SceneNode[] nodes =
        [
            new("repeated label", Matrix4x4.Identity, misplacedEye ? [1, 3] : [1]),
            new("repeated label", Matrix4x4.Identity, [2, 7, 8]),
            new("repeated label", Matrix4x4.Identity, misplacedEye ? [4, 5, 6] : [3, 4, 5, 6]),
            new("repeated label", Matrix4x4.Identity), new("repeated label", Matrix4x4.Identity),
            new("repeated label", Matrix4x4.Identity), new("repeated label", Matrix4x4.Identity),
            new("repeated label", Matrix4x4.Identity, [9]), new("repeated label", Matrix4x4.Identity, [10]),
            new("repeated label", Matrix4x4.Identity), new("repeated label", Matrix4x4.Identity)
        ];
        var joints = Enumerable.Range(0, nodes.Length).ToArray();
        return new ModelDocument(sourceFormat, "unrelated filename", [new SceneDefinition("actor", [0])], nodes, [],
            skins: [new SceneSkin("authored", joints, joints.Select(_ => Matrix4x4.Identity), 0, names)]);
    }

    /// <summary>Loads only the explicitly named known pair from the existing external corpus.</summary>
    /// <param name="actor">The verified actor prefix.</param>
    /// <returns>The prepared original model with its separately authored idle animation.</returns>
    private LegacyModelDocument Load(string actor)
    {
        var build = paths.Build(AweGame.JimmyVsNegatron);
        Assert.SkipUnless(build is not null, "Jimmy versus Negatron is not staged.");
        var model = build!.File($"grn/{actor}base.grn");
        var idle = build.File($"grn/{actor}idle.grn");
        Assert.SkipUnless(model is not null && idle is not null, $"The {actor} portrait fixtures are unavailable.");
        return Assert.IsType<LegacyModelDocument>(GrannyModelLoader.Load(model!, animationPath: idle));
    }

    /// <summary>Adopts the prepared document through production portable native admission.</summary>
    /// <param name="model">The original prepared model.</param>
    /// <returns>A new immutable normalized scene.</returns>
    private static ModelDocument Normalize(LegacyModelDocument model)
    {
        Assert.True(NativeModelPreviewAdmission.TryAdapt(model, out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        return scene;
    }

    /// <summary>Changes only optional semantic metadata to test absent and ambiguous bindings against unchanged geometry.</summary>
    /// <param name="model">The private test model.</param><param name="names">The replacement metadata.</param>
    private static void ReplaceNames(LegacyModelDocument model, IReadOnlyList<string>? names)
    {
        var old = model.Skins[0];
        model.Skins[0] = new ModelSkin
        {
            Name = old.Name,
            JointNodeIndices = old.JointNodeIndices,
            JointNames = names,
            InverseBindMatrices = old.InverseBindMatrices,
            SkeletonRootNodeIndex = old.SkeletonRootNodeIndex
        };
    }

    /// <summary>Fits actual face/shoulder pixels without imaginary box corners while preserving all hair and body depth.</summary>
    /// <param name="pose">The complete published actor pose.</param>
    /// <param name="binding">The source-resolved anatomy used only to size the crop.</param>
    /// <param name="measured">The independently measured face, axes and crop region.</param>
    private static void AssertFaceCropRetainsGeometry(ScenePoseWorkspace pose, GrnPortraitBinding binding,
        (PortraitRegion Region, Vector3 Facing, Vector3 Up) measured)
    {
        var token = TestContext.Current.CancellationToken;
        var full = new ScenePresentationWorkspace(pose.Document, pose.SceneIndex, token).MeasureBounds(pose, token)!;
        var camera = PortraitFraming.Create(full, measured.Facing, measured.Up, 1, .01, measured.Region);
        var selected = binding.RegionNodeIndices.ToHashSet();
        var occupiedExtent = 0f;
        var outsideCrop = false;
        for (var instanceIndex = 0; instanceIndex < pose.Instances.Count; instanceIndex++)
        {
            var instance = pose.Instances[instanceIndex];
            var primitive = pose.Document.Meshes[instance.MeshIndex].Primitives[instance.PrimitiveIndex];
            var skin = pose.Document.Skins[instance.SkinIndex!.Value];
            var positions = pose.GetWorldPositions(instanceIndex).ToArray();
            var influences = primitive.SkinInfluences!;
            foreach (var vertex in primitive.Indices)
            {
                var clip = Vector4.Transform(new Vector4(positions[vertex], 1), camera.ViewProjection);
                Assert.InRange(clip.Z, 0, 1);
                var extent = MathF.Max(MathF.Abs(clip.X), MathF.Abs(clip.Y));
                outsideCrop |= extent > 1;
                var offset = vertex * influences.InfluencesPerVertex;
                for (var slot = 0; slot < influences.InfluencesPerVertex; slot++)
                {
                    if (influences.Weights[offset + slot] <= 0 ||
                        !selected.Contains(skin.JointNodeIndices[influences.JointIndices[offset + slot]])) continue;
                    occupiedExtent = MathF.Max(occupiedExtent, extent);
                    Assert.InRange(extent, 0, 1);
                    break;
                }
            }
            Assert.Equal(positions, pose.GetWorldPositions(instanceIndex).ToArray());
        }
        // Real indexed geometry, rather than an empty AABB corner, reaches the ten-percent padded image edge.
        Assert.InRange(occupiedExtent, 1 / 1.1f - .0001f, 1 / 1.1f + .0001f);
        Assert.True(camera.Lens.VerticalExtent < full.Maximum.Y - full.Minimum.Y,
            "The face crop must be closer than the complete actor's height.");
        Assert.True(outsideCrop, "The complete model must remain present beyond the head-and-shoulders crop.");
    }
}
