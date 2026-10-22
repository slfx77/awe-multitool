// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Text.Json;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks the measured Biologist profile without assigning universal meaning to numbered GR2 bones.</summary>
public sealed class Gr2PortraitBindingTests(TestPaths paths)
{
    /// <summary>A retired source cancels before profile admission or any geometry traversal.</summary>
    [Fact]
    public void CanceledBindingDoesNotInspectTheSource()
    {
        var scene = Synthetic();
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.Throws<OperationCanceledException>(() => Gr2PortraitBinding.TryCreate(scene, canceled.Token));
    }

    /// <summary>The complete profile selects the head, accessories and proximal shoulders while excluding arms and legs.</summary>
    /// <param name="sourceFormat">The exact legacy or registered Granny 2 reader identity.</param>
    [Theory]
    [InlineData("Granny2")]
    [InlineData("awt.gr2")]
    public void CompleteProfileBindsWithoutUsingPresentationLabels(string sourceFormat)
    {
        var scene = Synthetic(sourceFormat);
        var binding = Assert.IsType<PortraitAnatomyBinding>(Gr2PortraitBinding.TryCreate(scene, TestContext.Current.CancellationToken));
        var dispatched = Assert.IsType<PortraitAnatomyBinding>(ModelPortraitBinding.TryCreate(scene, TestContext.Current.CancellationToken));
        Assert.Equal(binding.RegionNodeIndices, dispatched.RegionNodeIndices);
        var joints = Joints(scene);
        foreach (var name in new[] { "Bone_11", "Bone_12", "Bone_13", "Bone_15", "Bone_17", "Bone_18",
                     "Bone_19", "Bone_20", "Bone_21", "Bone_22", "Bone_26", "Bone_27" })
            Assert.Contains(joints[name], binding.RegionNodeIndices);
        foreach (var name in new[] { "Bone_00", "Bone_02", "Bone_03", "Bone_07", "Bone_23", "Bone_28", "Bone28" })
            Assert.DoesNotContain(joints[name], binding.RegionNodeIndices);
        Assert.All(scene.Nodes, node => Assert.Equal("repeated presentation label", node.Name));
        var frame = RestFrame(scene, binding);
        Assert.True(Vector3.Dot(frame.Facing, Vector3.UnitZ) > .999f);
        Assert.True(Vector3.Dot(frame.Up, Vector3.UnitY) > .999f);
        var dispatchedFrame = RestFrame(scene, dispatched);
        Assert.Equal(frame.Region.FaceAnchor, dispatchedFrame.Region.FaceAnchor);
        Assert.Equal(frame.Region.HeadAndShouldersBounds.Minimum, dispatchedFrame.Region.HeadAndShouldersBounds.Minimum);
        Assert.Equal(frame.Region.HeadAndShouldersBounds.Maximum, dispatchedFrame.Region.HeadAndShouldersBounds.Maximum);
        Assert.Equal(frame.Facing, dispatchedFrame.Facing);
        Assert.Equal(frame.Up, dispatchedFrame.Up);
    }

    /// <summary>Only exact Granny 2 identities can route the otherwise complete measured profile.</summary>
    /// <param name="sourceFormat">An unknown, differently cased or other-family identity.</param>
    [Theory]
    [InlineData("unknown")]
    [InlineData("AWT.GR2")]
    [InlineData("awt.grn")]
    [InlineData("awt.bfbb.appearance")]
    public void OtherSourceFormatsDoNotAuthorizeTheMeasuredProfile(string sourceFormat)
    {
        var scene = Synthetic(sourceFormat);
        Assert.Null(Gr2PortraitBinding.TryCreate(scene, TestContext.Current.CancellationToken));
        Assert.Null(ModelPortraitBinding.TryCreate(scene, TestContext.Current.CancellationToken));
    }

    /// <summary>A registered reader identity does not replace the measured rig's required authored metadata.</summary>
    [Fact]
    public void RegisteredIdentityStillRequiresAuthoredAnatomy()
    {
        var scene = Synthetic("awt.gr2");
        var skin = Assert.Single(scene.Skins);
        var changed = Copy(scene, skins: [new SceneSkin(skin.Name, skin.JointNodeIndices,
            skin.InverseBindMatrices, skin.SkeletonRootNodeIndex)]);
        Assert.Null(Gr2PortraitBinding.TryCreate(changed, TestContext.Current.CancellationToken));
        Assert.Null(ModelPortraitBinding.TryCreate(changed, TestContext.Current.CancellationToken));
    }

    /// <summary>Global node and skin palette permutations preserve the same measured face and crop geometry.</summary>
    /// <param name="reverseNodes">Whether all scene-node identities are reversed.</param>
    /// <param name="reversePalette">Whether authored names, binds and vertex palette lanes are reversed together.</param>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ReindexingKeepsAuthoredAnatomyAndAccessoryBindings(bool reverseNodes, bool reversePalette)
    {
        var original = Synthetic();
        var changed = Reindex(original, reverseNodes, reversePalette);
        var before = RestFrame(original, Assert.IsType<PortraitAnatomyBinding>(Gr2PortraitBinding.TryCreate(original, TestContext.Current.CancellationToken)));
        var after = RestFrame(changed, Assert.IsType<PortraitAnatomyBinding>(Gr2PortraitBinding.TryCreate(changed, TestContext.Current.CancellationToken)));
        Assert.Equal(before.Region.FaceAnchor, after.Region.FaceAnchor);
        Assert.Equal(before.Region.HeadAndShouldersBounds.Minimum, after.Region.HeadAndShouldersBounds.Minimum);
        Assert.Equal(before.Region.HeadAndShouldersBounds.Maximum, after.Region.HeadAndShouldersBounds.Maximum);
        Assert.Equal(before.Facing, after.Facing);
        Assert.Equal(before.Up, after.Up);
    }

    /// <summary>Filename and familiar numbered labels cannot compensate for absent or ambiguous authored metadata.</summary>
    /// <param name="kind">The unsupported authored-palette variation.</param>
    [Theory]
    [InlineData("absent")]
    [InlineData("duplicate")]
    [InlineData("renamed")]
    [InlineData("short")]
    [InlineData("wrong-kind")]
    public void IncompleteOrAmbiguousAuthoredIdentityDoesNotBind(string kind)
    {
        var scene = Synthetic();
        var skin = Assert.Single(scene.Skins);
        var names = Joints(scene).Keys.ToArray();
        if (kind == "duplicate") names[0] = names[1];
        if (kind == "renamed") names[28] = "bone_28";
        if (kind == "short") names = names[..^1];
        var extras = kind switch
        {
            "absent" => null,
            "wrong-kind" => "{\"aweJointNames\":33}",
            _ => Metadata(names)
        };
        var changed = Copy(scene, skins: [new SceneSkin(skin.Name, skin.JointNodeIndices,
            skin.InverseBindMatrices, skin.SkeletonRootNodeIndex, extras)]);
        Assert.Null(Gr2PortraitBinding.TryCreate(changed, TestContext.Current.CancellationToken));
    }

    /// <summary>The complete name set does not authorize a different source hierarchy.</summary>
    [Fact]
    public void ChangedNearestJointParentDoesNotBind()
    {
        var scene = Synthetic();
        var joints = Joints(scene);
        var nodes = scene.Nodes.ToArray();
        var eyebrowParent = Enumerable.Range(0, nodes.Length)
            .Single(index => nodes[index].Children.Contains(joints["Bone_19"]));
        var oldParent = joints["Bone_12"];
        var newParent = joints["Bone_13"];
        nodes[oldParent] = Node(nodes[oldParent], nodes[oldParent].Children.Where(child => child != eyebrowParent));
        nodes[newParent] = Node(nodes[newParent], nodes[newParent].Children.Append(eyebrowParent));
        Assert.Null(Gr2PortraitBinding.TryCreate(Copy(scene, nodes: nodes), TestContext.Current.CancellationToken));
    }

    /// <summary>A small additional positive lane is enough to contradict a measured accessory assignment.</summary>
    /// <param name="meshName">The exact accessory whose otherwise matching identity is insufficient.</param>
    [Theory]
    [InlineData("Hat")]
    [InlineData("Glasses")]
    [InlineData("R_Eyebrow")]
    [InlineData("L_Eyebrow")]
    public void AccessoryInfluenceMismatchDoesNotBind(string meshName)
    {
        var scene = Synthetic();
        var meshes = scene.Meshes.ToArray();
        var meshIndex = Array.FindIndex(meshes, mesh => mesh.Name == meshName);
        var primitive = Assert.Single(meshes[meshIndex].Primitives);
        var influences = primitive.SkinInfluences!;
        var lanes = influences.JointIndices.SelectMany(joint => new[] { joint, 0 }).ToArray();
        var weights = influences.Weights.SelectMany(weight => new[] { weight, 0f }).ToArray();
        weights[0] = .999f;
        weights[1] = .001f;
        meshes[meshIndex] = new SceneMesh(meshName, [Primitive(primitive, new SceneSkinInfluences(2, lanes, weights))]);
        Assert.Null(Gr2PortraitBinding.TryCreate(Copy(scene, meshes: meshes), TestContext.Current.CancellationToken));
        weights[0] = 1;
        weights[1] = 0;
        meshes[meshIndex] = new SceneMesh(meshName, [Primitive(primitive, new SceneSkinInfluences(2, lanes, weights))]);
        Assert.NotNull(Gr2PortraitBinding.TryCreate(Copy(scene, meshes: meshes), TestContext.Current.CancellationToken));
    }

    /// <summary>Ambiguous mesh identities, instances and rigs do not choose an arbitrary portrait subject.</summary>
    [Fact]
    public void RepeatedMeshOrRigIdentityDoesNotBind()
    {
        var scene = Synthetic();
        Assert.Null(Gr2PortraitBinding.TryCreate(Copy(scene, skins: [scene.Skins[0], scene.Skins[0]]), TestContext.Current.CancellationToken));
        var meshes = scene.Meshes.ToArray();
        meshes[2] = new SceneMesh("Hat", meshes[2].Primitives);
        Assert.Null(Gr2PortraitBinding.TryCreate(Copy(scene, meshes: meshes), TestContext.Current.CancellationToken));
        var nodes = scene.Nodes.ToArray();
        var glassNode = Array.FindIndex(nodes, node => node.MeshIndex == 2);
        var node = nodes[glassNode];
        nodes[glassNode] = new SceneNode(node.Name, node.LocalTransform, node.Children, meshIndex: 1, skinIndex: 0);
        Assert.Null(Gr2PortraitBinding.TryCreate(Copy(scene, nodes: nodes), TestContext.Current.CancellationToken));
    }

    /// <summary>The production Biologist model retains its measured accessories and facial anchor through idle replay.</summary>
    [CorpusFact]
    public void BiologistProductionPortraitFollowsTheSelectedIdlePose()
    {
        var build = paths.Build(AweGame.LightsCameraPants);
        Assert.SkipUnless(build is not null, "Lights Camera Pants is not staged.");
        var model = build.File("Models/biologist/biologist_model.GR2");
        var animation = build.File("Models/biologist/biologist_idle1.GR2");
        Assert.SkipUnless(model is not null && animation is not null, "The Biologist portrait sources are not staged.");
        var token = TestContext.Current.CancellationToken;
        var prepared = ModelPreviewBuilder.Prepare(new ModelPreviewRequest(ModelSource.Granny2, model,
            "biologist", AnimationPath: animation), cancellationToken: token);
        var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
        var binding = Assert.IsType<PortraitAnatomyBinding>(Gr2PortraitBinding.TryCreate(scene, TestContext.Current.CancellationToken));
        var joints = Joints(scene);
        foreach (var name in new[] { "Bone_17", "Bone_18", "Bone_19", "Bone_20" })
            Assert.Contains(joints[name], binding.RegionNodeIndices);
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
        evaluator.EvaluateRest(pose, token);
        // Independently evaluated source matrices: the authored face tilts 12.8 degrees above +Z.
        // See docs/granny-portrait-bindings.md for the fixture and measurement provenance.
        var rest = binding.MeasureFrame(pose, token);
        Assert.InRange(Vector3.Distance(rest.Facing, new Vector3(0.000000097f, 0.22174549f, 0.97510458f)), 0, .0001f);
        Assert.InRange(Vector3.Distance(rest.Up, new Vector3(-0.00042525f, 0.97510449f, -0.22174547f)), 0, .0001f);
        Assert.InRange(Vector3.Distance(rest.Region.FaceAnchor, new Vector3(0.04242560f, 108.97148132f, 26.34652710f)), 0, .001f);
        var duration = Assert.IsType<float>(Assert.Single(scene.Animations).DurationSeconds);
        Vector3? firstAnchor = null;
        foreach (var time in new[] { 0f, duration * .25f, 0f })
        {
            evaluator.EvaluateClip(pose, 0, time, token);
            var frame = binding.MeasureFrame(pose, token);
            var world = pose.WorldMatrices.Span;
            var expected = (world[joints["Bone_20"]].Translation * .5f + world[joints["Bone_19"]].Translation * .5f) * .5f +
                           (world[joints["Bone_15"]].Translation * .5f + world[joints["Bone_13"]].Translation * .5f) * .5f;
            Assert.Equal(expected, frame.Region.FaceAnchor);
            Assert.True(Vector3.Dot(frame.Facing, expected - world[joints["Bone_12"]].Translation) > 0);
            var full = new ScenePresentationWorkspace(scene, scene.DefaultSceneIndex, token).MeasureBounds(pose, token)!;
            Assert.True(frame.Region.HeadAndShouldersBounds.Maximum.Y - frame.Region.HeadAndShouldersBounds.Minimum.Y <
                full.Maximum.Y - full.Minimum.Y);
            if (time == 0 && firstAnchor is { } first) Assert.Equal(first, frame.Region.FaceAnchor);
            firstAnchor ??= frame.Region.FaceAnchor;
        }
    }

    /// <summary>Creates an independent minimal source-profile fixture with arbitrary repeated presentation labels.</summary>
    /// <param name="sourceFormat">The exact source identity to exercise without changing the rig or geometry.</param>
    /// <returns>One measured hierarchy, five simple skinned triangles and retained authored names.</returns>
    private static ModelDocument Synthetic(string sourceFormat = "Granny2")
    {
        var names = Enumerable.Range(0, 32).Select(index => $"Bone_{index:00}").Append("Bone28").ToArray();
        int[] parents = [-1, 0, 1, 2, 3, 4, 5, 2, 7, 8, 9, 2, 11, 12, 13, 13, 13,
            12, 12, 12, 12, 11, 21, 22, 23, 24, 11, 26, 27, 28, 29, 2, 28];
        var points = new Vector3[names.Length];
        points[11] = new Vector3(0, 1, 0);
        points[12] = new Vector3(0, 2, 0);
        points[13] = new Vector3(0, 2, 1);
        points[15] = new Vector3(0, 2.25f, 1);
        points[17] = new Vector3(0, 4, 0);
        points[18] = new Vector3(0, 3, 1);
        points[19] = new Vector3(-1, 3, 1);
        points[20] = new Vector3(1, 3, 1);
        points[21] = new Vector3(-1, 1, 0);
        points[22] = new Vector3(-2, 1, 0);
        points[26] = new Vector3(1, 1, 0);
        points[27] = new Vector3(2, 1, 0);
        var nodes = new List<SceneNode>();
        for (var index = 0; index < names.Length; index++)
        {
            var local = points[index] - (parents[index] < 0 ? Vector3.Zero : points[parents[index]]);
            nodes.Add(new SceneNode("repeated presentation label", Matrix4x4.CreateTranslation(local), [index * 2 + 1]));
            var children = Enumerable.Range(0, names.Length).Where(child => parents[child] == index).Select(child => child * 2);
            nodes.Add(new SceneNode("repeated presentation label", Matrix4x4.Identity, children));
        }
        var meshes = new List<SceneMesh>();
        (string Name, int Joint)[] identities = [("[MESH] Winthorp", 12), ("Hat", 17), ("Glasses", 18),
            ("R_Eyebrow", 19), ("L_Eyebrow", 20)];
        foreach (var (name, joint) in identities)
        {
            var vertices = new[] { points[joint], points[joint] + Vector3.UnitX * .1f, points[joint] + Vector3.UnitY * .1f }
                .Select(point => new SceneVertex(point, Vector3.UnitZ, Vector4.One, Vector2.Zero));
            meshes.Add(new SceneMesh(name, [new ScenePrimitive(name, vertices, [0, 1, 2],
                skinInfluences: new SceneSkinInfluences(1, [joint, joint, joint], [1, 1, 1]))]));
            nodes.Add(new SceneNode("repeated presentation label", Matrix4x4.Identity, meshIndex: meshes.Count - 1, skinIndex: 0));
        }
        var root = nodes.Count;
        int[] rootIndices = [0];
        nodes.Add(new SceneNode("repeated presentation label", Matrix4x4.CreateTranslation(3, 1, -2),
            rootIndices.Concat(Enumerable.Range(names.Length * 2, meshes.Count))));
        var skin = new SceneSkin("arbitrary label", Enumerable.Range(0, names.Length).Select(index => index * 2 + 1),
            points.Select(point => Matrix4x4.CreateTranslation(-point)), 0, Metadata(names));
        return new ModelDocument(sourceFormat, "unrelated filename", [new SceneDefinition("scene", [root])],
            nodes, meshes, skins: [skin]);
    }

    /// <summary>Permutes semantic index domains together while leaving every local transform and source identity unchanged.</summary>
    private static ModelDocument Reindex(ModelDocument source, bool reverseNodes, bool reversePalette)
    {
        var skin = source.Skins[0];
        int MapNode(int index) => reverseNodes ? source.Nodes.Count - index - 1 : index;
        int MapPalette(int index) => reversePalette ? skin.JointNodeIndices.Count - index - 1 : index;
        var nodes = new SceneNode[source.Nodes.Count];
        for (var index = 0; index < nodes.Length; index++)
            nodes[MapNode(index)] = Node(source.Nodes[index], source.Nodes[index].Children.Select(MapNode));
        var palette = Enumerable.Range(0, skin.JointNodeIndices.Count).OrderBy(MapPalette).ToArray();
        var names = Joints(source).Keys.ToArray();
        var changedSkin = new SceneSkin(skin.Name, palette.Select(index => MapNode(skin.JointNodeIndices[index])),
            palette.Select(index => skin.InverseBindMatrices[index]), MapNode(skin.SkeletonRootNodeIndex!.Value),
            Metadata(palette.Select(index => names[index])));
        var meshes = source.Meshes.Select(mesh => new SceneMesh(mesh.Name, mesh.Primitives.Select(primitive =>
            Primitive(primitive, new SceneSkinInfluences(primitive.SkinInfluences!.InfluencesPerVertex,
                primitive.SkinInfluences.JointIndices.Select(MapPalette), primitive.SkinInfluences.Weights)))));
        return new ModelDocument(source.SourceFormat, source.Name,
            source.Scenes.Select(scene => new SceneDefinition(scene.Name, scene.RootNodeIndices.Select(MapNode))),
            nodes, meshes, skins: [changedSkin]);
    }

    /// <summary>Measures one rest pose through the shared production binding.</summary>
    private static (PortraitRegion Region, Vector3 Facing, Vector3 Up) RestFrame(ModelDocument scene, PortraitAnatomyBinding binding)
    {
        var token = TestContext.Current.CancellationToken;
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
        evaluator.EvaluateRest(pose, token);
        return binding.MeasureFrame(pose, token);
    }

    /// <summary>Reads the fixture or corpus authored names in palette order, independently of presentation labels.</summary>
    private static Dictionary<string, int> Joints(ModelDocument scene)
    {
        var skin = Assert.Single(scene.Skins);
        using var metadata = JsonDocument.Parse(skin.ExtrasJson!);
        return metadata.RootElement.GetProperty("aweJointNames").EnumerateArray()
            .Select((name, index) => (Name: name.GetString()!, Node: skin.JointNodeIndices[index]))
            .ToDictionary(item => item.Name, item => item.Node, StringComparer.Ordinal);
    }

    /// <summary>Serializes exact source names without rewriting punctuation or case.</summary>
    private static string Metadata(IEnumerable<string> names)
    {
        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WritePropertyName("aweJointNames");
            writer.WriteStartArray();
            foreach (var name in names)
            {
                writer.WriteStringValue(name);
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>Replaces only a synthetic node's child indices.</summary>
    private static SceneNode Node(SceneNode source, IEnumerable<int> children) =>
        new(source.Name, source.LocalTransform, children, source.MeshIndex, source.ExtrasJson, source.SkinIndex);

    /// <summary>Replaces only a synthetic primitive's authored skin lanes.</summary>
    private static ScenePrimitive Primitive(ScenePrimitive source, SceneSkinInfluences influences) =>
        new(source.Name, source.Vertices, source.Indices, source.MaterialIndex, skinInfluences: influences);

    /// <summary>Replaces selected synthetic collections while preserving explicit scene roots.</summary>
    private static ModelDocument Copy(ModelDocument source, IEnumerable<SceneNode>? nodes = null,
        IEnumerable<SceneMesh>? meshes = null, IEnumerable<SceneSkin>? skins = null) =>
        new(source.SourceFormat, source.Name, source.Scenes, nodes ?? source.Nodes, meshes ?? source.Meshes,
            skins: skins ?? source.Skins);
}
