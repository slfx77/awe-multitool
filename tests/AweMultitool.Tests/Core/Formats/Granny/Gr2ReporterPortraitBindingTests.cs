// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks the measured reporter rig using explicit paired eye and mouth-side controls without inferred lip roles.</summary>
/// <param name="paths">The existing staged-corpus locator used only by the production-model test.</param>
public sealed class Gr2ReporterPortraitBindingTests(TestPaths paths)
{
    private static readonly string[] AuthoredNames =
    [
        "Bip01", "Bip01 Pelvis", "Bip01 Spine", "Bip01 Spine1", "Bip01 Neck", "Bip01 Head",
        "Box09", "Box08", "Box07", "Box06", "Box02", "Box03", "Box04", "Box05",
        "Bip01 R Thigh", "Bip01 R Calf", "Bip01 R Foot", "Bip01 R Toe0",
        "Bip01 L Thigh", "Bip01 L Calf", "Bip01 L Foot", "Bip01 L Toe0",
        "Bip01 L Clavicle", "Bip01 L UpperArm", "Bip01 L Forearm", "Bip01 L Hand",
        "Bip01 L Finger1", "Bip01 L Finger11", "Bip01 L Finger12", "Bip01 L Finger0", "Bip01 L Finger01", "Bip01 L Finger02",
        "Bip01 R Clavicle", "Bip01 R UpperArm", "Bip01 R Forearm", "Bip01 R Hand",
        "Bip01 R Finger0", "Bip01 R Finger01", "Bip01 R Finger02", "Bip01 R Finger1", "Bip01 R Finger11", "Bip01 R Finger12"
    ];

    /// <summary>The complete source profile binds a small synthetic mesh independently of filenames, presentation labels or vertex count.</summary>
    /// <param name="sourceFormat">The exact legacy or registered Granny 2 reader identity.</param>
    [Theory]
    [InlineData("Granny2")]
    [InlineData("awt.gr2")]
    public void MeasuredProfileSelectsHeadAndProximalShoulders(string sourceFormat)
    {
        var scene = Synthetic(sourceFormat);
        var binding = Assert.IsType<PortraitAnatomyBinding>(Gr2PortraitBinding.TryCreate(scene, TestContext.Current.CancellationToken));
        var dispatched = Assert.IsType<PortraitAnatomyBinding>(ModelPortraitBinding.TryCreate(scene, TestContext.Current.CancellationToken));
        Assert.Equal(binding.RegionNodeIndices, dispatched.RegionNodeIndices);
        var joints = Joints(scene);
        foreach (var name in new[] { "Bip01 Head", "Bip01 Neck", "Box09", "Box08", "Box07", "Box06", "Box02", "Box03", "Box04", "Box05",
                     "Bip01 L Clavicle", "Bip01 L UpperArm", "Bip01 R Clavicle", "Bip01 R UpperArm" })
            Assert.Contains(joints[name], binding.RegionNodeIndices);
        foreach (var name in new[] { "Bip01 Pelvis", "Bip01 Spine1", "Bip01 L Forearm", "Bip01 R Forearm", "Bip01 L Hand", "Bip01 R Hand",
                     "Bip01 R Thigh", "Bip01 L Foot" })
            Assert.DoesNotContain(joints[name], binding.RegionNodeIndices);
        Assert.All(scene.Nodes, node => Assert.Equal("repeated display label", node.Name));
        Assert.NotEqual(1395, Assert.Single(Assert.Single(scene.Meshes).Primitives).Vertices.Count);
        var frame = RestFrame(scene, binding);
        Assert.Equal(new Vector3(3, 3, -1), frame.Region.FaceAnchor);
        Assert.Equal(Vector3.UnitZ, frame.Facing);
        Assert.Equal(Vector3.UnitY, frame.Up);
        var dispatchedFrame = RestFrame(scene, dispatched);
        Assert.Equal(frame.Region.FaceAnchor, dispatchedFrame.Region.FaceAnchor);
        Assert.Equal(frame.Region.HeadAndShouldersBounds.Minimum, dispatchedFrame.Region.HeadAndShouldersBounds.Minimum);
        Assert.Equal(frame.Region.HeadAndShouldersBounds.Maximum, dispatchedFrame.Region.HeadAndShouldersBounds.Maximum);
        Assert.Equal(frame.Facing, dispatchedFrame.Facing);
        Assert.Equal(frame.Up, dispatchedFrame.Up);
    }

    /// <summary>Node and palette permutations retain the measured semantic frame and posed region.</summary>
    /// <param name="reverseNodes">Whether global scene identities are reversed.</param>
    /// <param name="reversePalette">Whether names, bind matrices and influence slots are reversed together.</param>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ReindexingPreservesPairedControlFrame(bool reverseNodes, bool reversePalette)
    {
        var original = Synthetic();
        var changed = Reindex(original, reverseNodes, reversePalette);
        var token = TestContext.Current.CancellationToken;
        var before = RestFrame(original, Assert.IsType<PortraitAnatomyBinding>(Gr2PortraitBinding.TryCreate(original, token)));
        var after = RestFrame(changed, Assert.IsType<PortraitAnatomyBinding>(Gr2PortraitBinding.TryCreate(changed, token)));
        Assert.Equal(before.Region.FaceAnchor, after.Region.FaceAnchor);
        Assert.Equal(before.Region.HeadAndShouldersBounds.Minimum, after.Region.HeadAndShouldersBounds.Minimum);
        Assert.Equal(before.Region.HeadAndShouldersBounds.Maximum, after.Region.HeadAndShouldersBounds.Maximum);
        Assert.Equal(before.Facing, after.Facing);
        Assert.Equal(before.Up, after.Up);
    }

    /// <summary>Familiar controls or mesh names cannot substitute incomplete or ambiguous authored identity.</summary>
    /// <param name="kind">The independent metadata or subject ambiguity.</param>
    [Theory]
    [InlineData("absent")]
    [InlineData("duplicate")]
    [InlineData("renamed")]
    [InlineData("short")]
    [InlineData("wrong-kind")]
    [InlineData("mesh-name")]
    [InlineData("two-skins")]
    [InlineData("two-scenes")]
    [InlineData("two-instances")]
    public void InvalidOrAmbiguousReporterIdentityDoesNotBind(string kind)
    {
        var scene = Synthetic();
        var skin = Assert.Single(scene.Skins);
        var names = AuthoredNames.ToArray();
        if (kind == "duplicate") names[6] = names[7];
        if (kind == "renamed") names[6] = "box09";
        if (kind == "short") names = names[..^1];
        var metadata = kind switch { "absent" => null, "wrong-kind" => "{\"aweJointNames\":42}", _ => Metadata(names) };
        var changed = Copy(scene, skins: [new SceneSkin(skin.Name, skin.JointNodeIndices,
            skin.InverseBindMatrices, skin.SkeletonRootNodeIndex, metadata)]);
        if (kind == "mesh-name") changed = Copy(scene, meshes: [new SceneMesh("Reporter", scene.Meshes[0].Primitives)]);
        if (kind == "two-skins") changed = Copy(scene, skins: [skin, skin]);
        if (kind == "two-scenes") changed = Copy(scene, scenes: [scene.Scenes[0], scene.Scenes[0]]);
        if (kind == "two-instances")
        {
            var nodes = scene.Nodes.ToList();
            var duplicate = nodes.Count;
            nodes.Add(new SceneNode("repeated display label", Matrix4x4.Identity, meshIndex: 0, skinIndex: 0));
            var root = scene.Scenes[0].RootNodeIndices[0];
            nodes[root] = Node(nodes[root], nodes[root].Children.Append(duplicate));
            changed = Copy(scene, nodes: nodes);
        }
        Assert.Null(Gr2PortraitBinding.TryCreate(changed, TestContext.Current.CancellationToken));
    }

    /// <summary>Preserving all names while moving a mouth-side control to another nearest joint invalidates the measured profile.</summary>
    [Fact]
    public void ChangedNearestJointHierarchyDoesNotBind()
    {
        var scene = Synthetic();
        var joints = Joints(scene);
        var nodes = scene.Nodes.ToArray();
        var bridge = Enumerable.Range(0, nodes.Length).Single(index => nodes[index].Children.Contains(joints["Box05"]));
        var oldParent = joints["Box02"];
        var newParent = joints["Box03"];
        nodes[oldParent] = Node(nodes[oldParent], nodes[oldParent].Children.Where(child => child != bridge));
        nodes[newParent] = Node(nodes[newParent], nodes[newParent].Children.Append(bridge));
        Assert.Null(Gr2PortraitBinding.TryCreate(Copy(scene, nodes: nodes), TestContext.Current.CancellationToken));
    }

    /// <summary>Each measured eye and mouth-side control must influence indexed geometry; an unused vertex cannot provide that evidence.</summary>
    /// <param name="control">The exact source control removed from all indexed positive lanes.</param>
    [Theory]
    [InlineData("Box09")]
    [InlineData("Box08")]
    [InlineData("Box05")]
    [InlineData("Box04")]
    public void MissingIndexedFacialInfluenceDoesNotBind(string control)
    {
        var scene = Synthetic();
        var primitive = Assert.Single(scene.Meshes[0].Primitives);
        var influences = primitive.SkinInfluences!;
        var controlPalette = Array.IndexOf(AuthoredNames, control);
        var headPalette = Array.IndexOf(AuthoredNames, "Bip01 Head");
        var lanes = influences.JointIndices.Select(index => index == controlPalette ? headPalette : index).Append(controlPalette);
        var replacement = new ScenePrimitive(primitive.Name, primitive.Vertices.Append(primitive.Vertices[0]), primitive.Indices,
            skinInfluences: new SceneSkinInfluences(1, lanes, influences.Weights.Append(1)));
        Assert.Null(Gr2PortraitBinding.TryCreate(Copy(scene, meshes: [new SceneMesh("reporter", [replacement])]),
            TestContext.Current.CancellationToken));
    }

    /// <summary>Indexed vertices require finite nonnegative lanes, valid positive palette identities and at least one positive contribution.</summary>
    /// <param name="kind">The malformed or absent indexed influence.</param>
    [Theory]
    [InlineData("missing")]
    [InlineData("negative")]
    [InlineData("zero")]
    [InlineData("nan")]
    [InlineData("infinite")]
    [InlineData("negative-palette")]
    [InlineData("past-palette")]
    public void InvalidIndexedWeightsDoNotBind(string kind)
    {
        var scene = Synthetic();
        var primitive = Assert.Single(scene.Meshes[0].Primitives);
        var lanes = primitive.SkinInfluences!.JointIndices.ToArray();
        var weights = primitive.SkinInfluences.Weights.ToArray();
        switch (kind)
        {
            case "negative": weights[0] = -.1f; break;
            case "zero": weights[0] = 0; break;
            case "nan": weights[0] = float.NaN; break;
            case "infinite": weights[0] = float.PositiveInfinity; break;
            case "negative-palette": lanes[0] = -1; break;
            case "past-palette": lanes[0] = AuthoredNames.Length; break;
        }
        var replacement = new ScenePrimitive(primitive.Name, primitive.Vertices, primitive.Indices,
            skinInfluences: kind == "missing" ? null : new SceneSkinInfluences(1, lanes, weights));
        Assert.Null(Gr2PortraitBinding.TryCreate(Copy(scene, meshes: [new SceneMesh("reporter", [replacement])]),
            TestContext.Current.CancellationToken));
    }

    /// <summary>Source retirement cancels profile admission without publishing a binding.</summary>
    [Fact]
    public void CanceledReporterBindingPreservesTheCallerToken()
    {
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        var error = Assert.Throws<OperationCanceledException>(() => Gr2PortraitBinding.TryCreate(Synthetic(), canceled.Token));
        Assert.Equal(canceled.Token, error.CancellationToken);
    }

    /// <summary>The production reporter retains the independently measured rest anchor and axes using paired mouth-side controls.</summary>
    [CorpusFact]
    public void ReporterProductionRestFrameMatchesMeasuredAnatomy()
    {
        var build = paths.Build(AweGame.LightsCameraPants);
        Assert.SkipUnless(build is not null, "Lights Camera Pants is not staged.");
        var model = build.File("Models/NewsReporter/reporter_model.GR2");
        Assert.SkipUnless(model is not null, "The reporter model is not staged.");
        var token = TestContext.Current.CancellationToken;
        var prepared = ModelPreviewBuilder.Prepare(new ModelPreviewRequest(ModelSource.Granny2, model,
            "reporter"), cancellationToken: token);
        var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
        var binding = Assert.IsType<PortraitAnatomyBinding>(Gr2PortraitBinding.TryCreate(scene, token));
        var frame = RestFrame(scene, binding);
        Assert.InRange(Vector3.Distance(frame.Region.FaceAnchor, new Vector3(.0037856102f, 182.12881f, 22.303108f)), 0, .001f);
        Assert.InRange(Vector3.Distance(frame.Facing, new Vector3(-6.7737844e-8f, .0051788907f, .9999866f)), 0, .0001f);
        Assert.InRange(Vector3.Distance(frame.Up, new Vector3(-8.482849e-5f, .9999866f, -.0051788907f)), 0, .0001f);
        var joints = Joints(scene);
        Assert.Contains(joints["Box05"], binding.RegionNodeIndices);
        Assert.Contains(joints["Box04"], binding.RegionNodeIndices);
        Assert.DoesNotContain(joints["Bip01 L Forearm"], binding.RegionNodeIndices);
        Assert.DoesNotContain(joints["Bip01 R Forearm"], binding.RegionNodeIndices);
    }

    /// <summary>Builds the measured nearest-joint hierarchy with arbitrary bridge nodes and one small triangle per authored joint.</summary>
    /// <param name="sourceFormat">The source identity to exercise without changing the measured fixture.</param>
    /// <returns>A single reporter mesh and rig with positive facial influences, independent of production vertex counts.</returns>
    private static ModelDocument Synthetic(string sourceFormat = "Granny2")
    {
        int[] parents = [-1, 0, 1, 2, 3, 4, 5, 5, 5, 5, 5, 10, 10, 10, 2, 14, 15, 16,
            2, 18, 19, 20, 4, 22, 23, 24, 25, 26, 27, 25, 29, 30, 4, 32, 33, 34, 35, 36, 37, 35, 39, 40];
        var points = new Vector3[AuthoredNames.Length];
        points[4] = new Vector3(0, 1, 0); points[5] = new Vector3(0, 2, 0);
        points[6] = new Vector3(1, 3, 1); points[7] = new Vector3(-1, 3, 1);
        points[8] = new Vector3(1, 4, 1); points[9] = new Vector3(-1, 4, 1);
        points[10] = new Vector3(0, 1, 1); points[11] = new Vector3(0, .5f, 1);
        points[12] = new Vector3(-2, 1, 1); points[13] = new Vector3(2, 1, 1);
        points[22] = new Vector3(1, 1, 0); points[23] = new Vector3(2, 1, 0);
        points[32] = new Vector3(-1, 1, 0); points[33] = new Vector3(-2, 1, 0);
        var nodes = new List<SceneNode>();
        for (var index = 0; index < AuthoredNames.Length; index++)
        {
            var local = points[index] - (parents[index] < 0 ? Vector3.Zero : points[parents[index]]);
            nodes.Add(new SceneNode("repeated display label", Matrix4x4.CreateTranslation(local), [index * 2 + 1]));
            nodes.Add(new SceneNode("repeated display label", Matrix4x4.Identity,
                Enumerable.Range(0, parents.Length).Where(child => parents[child] == index).Select(child => child * 2)));
        }
        var vertices = points.SelectMany(point => new[] { point, point + Vector3.UnitX * .1f, point + Vector3.UnitY * .1f })
            .Select(point => new SceneVertex(point, Vector3.UnitZ, Vector4.One, Vector2.Zero)).ToArray();
        var primitive = new ScenePrimitive("unrelated primitive label", vertices, Enumerable.Range(0, vertices.Length),
            skinInfluences: new SceneSkinInfluences(1, Enumerable.Range(0, vertices.Length).Select(index => index / 3),
                Enumerable.Repeat(1f, vertices.Length)));
        var instance = nodes.Count;
        nodes.Add(new SceneNode("repeated display label", Matrix4x4.Identity, meshIndex: 0, skinIndex: 0));
        var root = nodes.Count;
        nodes.Add(new SceneNode("repeated display label", Matrix4x4.CreateTranslation(3, 1, -2), [0, instance]));
        var skin = new SceneSkin("unrelated rig label", Enumerable.Range(0, AuthoredNames.Length).Select(index => index * 2 + 1),
            points.Select(point => Matrix4x4.CreateTranslation(-point)), 0, Metadata(AuthoredNames));
        return new ModelDocument(sourceFormat, "unrelated model filename", [new SceneDefinition("scene", [root])],
            nodes, [new SceneMesh("reporter", [primitive])], skins: [skin]);
    }

    /// <summary>Permutes global nodes and skin palette entries while retaining all corresponding metadata and influence references.</summary>
    /// <param name="source">The original owned synthetic scene.</param>
    /// <param name="reverseNodes">Whether to reverse global node identities.</param>
    /// <param name="reversePalette">Whether to reverse the skin palette.</param>
    /// <returns>A separate document representing the same geometry and anatomy.</returns>
    private static ModelDocument Reindex(ModelDocument source, bool reverseNodes, bool reversePalette)
    {
        var skin = source.Skins[0];
        var nodeMap = Enumerable.Range(0, source.Nodes.Count).Select(index => reverseNodes ? source.Nodes.Count - index - 1 : index).ToArray();
        var paletteMap = Enumerable.Range(0, skin.JointNodeIndices.Count).Select(index => reversePalette ? skin.JointNodeIndices.Count - index - 1 : index).ToArray();
        var nodes = new SceneNode[source.Nodes.Count];
        for (var index = 0; index < nodes.Length; index++)
            nodes[nodeMap[index]] = Node(source.Nodes[index], source.Nodes[index].Children.Select(child => nodeMap[child]));
        var order = Enumerable.Range(0, paletteMap.Length).OrderBy(index => paletteMap[index]).ToArray();
        var changedSkin = new SceneSkin(skin.Name, order.Select(index => nodeMap[skin.JointNodeIndices[index]]),
            order.Select(index => skin.InverseBindMatrices[index]), nodeMap[skin.SkeletonRootNodeIndex!.Value],
            Metadata(order.Select(index => AuthoredNames[index])));
        var meshes = source.Meshes.Select(mesh => new SceneMesh(mesh.Name, mesh.Primitives.Select(primitive =>
            new ScenePrimitive(primitive.Name, primitive.Vertices, primitive.Indices, primitive.MaterialIndex,
                skinInfluences: new SceneSkinInfluences(primitive.SkinInfluences!.InfluencesPerVertex,
                    primitive.SkinInfluences.JointIndices.Select(index => paletteMap[index]), primitive.SkinInfluences.Weights)))));
        return new ModelDocument(source.SourceFormat, source.Name,
            source.Scenes.Select(scene => new SceneDefinition(scene.Name, scene.RootNodeIndices.Select(index => nodeMap[index]))),
            nodes, meshes, skins: [changedSkin]);
    }

    /// <summary>Measures the exact document's published rest pose through production scene evaluation.</summary>
    /// <param name="scene">The bound source document.</param><param name="binding">Its admitted anatomy binding.</param>
    /// <returns>The independently owned region and posed axes.</returns>
    private static (PortraitRegion Region, Vector3 Facing, Vector3 Up) RestFrame(ModelDocument scene, PortraitAnatomyBinding binding)
    {
        var token = TestContext.Current.CancellationToken;
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
        evaluator.EvaluateRest(pose, token);
        return binding.MeasureFrame(pose, token);
    }

    /// <summary>Resolves authored palette identities without interpreting generated display labels.</summary>
    /// <param name="scene">A scene with one authored rig.</param><returns>Exact names mapped to current global node identities.</returns>
    private static Dictionary<string, int> Joints(ModelDocument scene)
    {
        var skin = Assert.Single(scene.Skins);
        using var metadata = JsonDocument.Parse(skin.ExtrasJson!);
        return metadata.RootElement.GetProperty("aweJointNames").EnumerateArray()
            .Select((name, index) => (Name: name.GetString()!, Node: skin.JointNodeIndices[index]))
            .ToDictionary(item => item.Name, item => item.Node, StringComparer.Ordinal);
    }

    /// <summary>Serializes test-authored palette names with exact source punctuation and case.</summary>
    /// <param name="names">The palette-ordered authored names.</param><returns>Source identity metadata.</returns>
    private static string Metadata(IEnumerable<string> names) => SceneJson.Serialize(new JsonObject
    {
        ["aweJointNames"] = new JsonArray(names.Select(name => (JsonNode?)JsonValue.Create(name)).ToArray())
    });

    /// <summary>Replaces hierarchy edges while preserving a node's transform, skin and mesh identity.</summary>
    /// <param name="source">The original node.</param><param name="children">Replacement child identities.</param><returns>The changed node.</returns>
    private static SceneNode Node(SceneNode source, IEnumerable<int> children) =>
        new(source.Name, source.LocalTransform, children, source.MeshIndex, source.ExtrasJson, source.SkinIndex);

    /// <summary>Replaces selected fixture collections while retaining every untouched source domain.</summary>
    /// <param name="source">The original fixture.</param><param name="nodes">Optional replacement nodes.</param>
    /// <param name="meshes">Optional replacement meshes.</param><param name="skins">Optional replacement rigs.</param>
    /// <param name="scenes">Optional replacement scene roots.</param><returns>The independently owned changed fixture.</returns>
    private static ModelDocument Copy(ModelDocument source, IEnumerable<SceneNode>? nodes = null,
        IEnumerable<SceneMesh>? meshes = null, IEnumerable<SceneSkin>? skins = null, IEnumerable<SceneDefinition>? scenes = null) =>
        new(source.SourceFormat, source.Name, scenes ?? source.Scenes, nodes ?? source.Nodes, meshes ?? source.Meshes,
            skins: skins ?? source.Skins);
}
