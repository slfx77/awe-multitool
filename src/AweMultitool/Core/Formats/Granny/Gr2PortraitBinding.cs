// SPDX-License-Identifier: 0BSD
using System.Text.Json;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Recognizes the measured Lights, Camera, Pants! Biologist/Winthorp rig for native portraits.</summary>
/// <remarks>Numbered bones have meaning only within this complete source profile: the exact 33 authored
/// names, nearest-joint hierarchy, five mesh identities and four accessory influence assignments must agree.
/// The measured facial landmarks are Bone_12 (head), Bone_20/Bone_19 (left/right eyebrow), and
/// Bone_15/Bone_13 (upper/lower lip). No filename, generated node suffix or universal numbered-bone
/// convention supplies anatomy. Unsupported or ambiguous rigs retain their caller's ordinary framing.</remarks>
internal static class Gr2PortraitBinding
{
    private static readonly (string Name, string? Parent)[] BiologistHierarchy =
    [
        ("Bone_00", null), ("Bone_01", "Bone_00"), ("Bone_02", "Bone_01"),
        ("Bone_03", "Bone_02"), ("Bone_04", "Bone_03"), ("Bone_05", "Bone_04"), ("Bone_06", "Bone_05"),
        ("Bone_07", "Bone_02"), ("Bone_08", "Bone_07"), ("Bone_09", "Bone_08"), ("Bone_10", "Bone_09"),
        ("Bone_31", "Bone_02"), ("Bone_11", "Bone_02"), ("Bone_12", "Bone_11"),
        ("Bone_20", "Bone_12"), ("Bone_19", "Bone_12"), ("Bone_18", "Bone_12"), ("Bone_17", "Bone_12"),
        ("Bone_13", "Bone_12"), ("Bone_14", "Bone_13"), ("Bone_15", "Bone_13"), ("Bone_16", "Bone_13"),
        ("Bone_21", "Bone_11"), ("Bone_22", "Bone_21"), ("Bone_23", "Bone_22"),
        ("Bone_24", "Bone_23"), ("Bone_25", "Bone_24"), ("Bone_26", "Bone_11"),
        ("Bone_27", "Bone_26"), ("Bone_28", "Bone_27"), ("Bone28", "Bone_28"),
        ("Bone_29", "Bone_28"), ("Bone_30", "Bone_29")
    ];

    private static readonly (string Mesh, string? Joint)[] BiologistMeshes =
    [
        ("[MESH] Winthorp", null), ("Hat", "Bone_17"), ("Glasses", "Bone_18"),
        ("R_Eyebrow", "Bone_19"), ("L_Eyebrow", "Bone_20")
    ];

    /// <summary>Resolves one complete verified profile using source palette identities and actual scene indices.</summary>
    /// <param name="scene">The immutable normalized Granny 2 scene borrowed by a successful binding.</param>
    /// <param name="cancellationToken">Cancels profile admission, hierarchy traversal and indexed influence checks.</param>
    /// <returns>A shared anatomy binding, or null when the complete measured profile is absent or ambiguous.</returns>
    /// <exception cref="ArgumentNullException">The scene is null.</exception>
    /// <exception cref="OperationCanceledException">Profile resolution is canceled.</exception>
    internal static PortraitAnatomyBinding? TryCreate(ModelDocument scene, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scene);
        cancellationToken.ThrowIfCancellationRequested();
        if (scene.SourceFormat != "Granny2" || scene.Skins.Count != 1 || scene.Scenes.Count != 1 ||
            scene.Meshes.Count != BiologistMeshes.Length || !TryJoints(scene, out var joints, cancellationToken)) return null;
        var parents = Parents(scene, cancellationToken);
        if (parents is null) return null;
        var jointNodes = joints.Values.ToHashSet();
        foreach (var (name, parentName) in BiologistHierarchy)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var parent = parents[joints[name]];
            while (parent >= 0 && !jointNodes.Contains(parent))
            {
                cancellationToken.ThrowIfCancellationRequested();
                parent = parents[parent];
            }
            if (parent != (parentName is null ? -1 : joints[parentName])) return null;
        }
        var reachable = Descendants(scene, scene.Scenes[0].RootNodeIndices, cancellationToken);
        if (reachable is null || jointNodes.Any(node => !reachable.Contains(node)) ||
            !MatchesMeshes(scene, joints, reachable, cancellationToken)) return null;

        var region = Descendants(scene, [joints["Bone_12"]], cancellationToken)!;
        foreach (var name in new[] { "Bone_11", "Bone_21", "Bone_22", "Bone_26", "Bone_27" })
            region.Add(joints[name]);
        cancellationToken.ThrowIfCancellationRequested();
        return new PortraitAnatomyBinding(scene, joints["Bone_12"], joints["Bone_20"], joints["Bone_19"],
            joints["Bone_15"], joints["Bone_13"], region.Order().ToArray());
    }

    /// <summary>Accepts only the complete exact authored palette, retaining no generated scene labels.</summary>
    /// <param name="scene">The candidate single-skin scene.</param>
    /// <param name="joints">A unique authored-name to global-node map only when the entire palette agrees.</param>
    /// <param name="cancellationToken">Cancels bounded authored-name inspection.</param>
    /// <returns>Whether every measured source identity occurs exactly once at a distinct valid node.</returns>
    private static bool TryJoints(ModelDocument scene, out Dictionary<string, int> joints, CancellationToken cancellationToken)
    {
        joints = new Dictionary<string, int>(StringComparer.Ordinal);
        var skin = scene.Skins[0];
        if (skin.JointNodeIndices.Count != BiologistHierarchy.Length || skin.ExtrasJson is not { } extras) return false;
        using var metadata = JsonDocument.Parse(extras);
        if (!metadata.RootElement.TryGetProperty("aweJointNames", out var names) ||
            names.ValueKind != JsonValueKind.Array || names.GetArrayLength() != BiologistHierarchy.Length) return false;
        var nodes = new HashSet<int>();
        var index = 0;
        foreach (var value in names.EnumerateArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var node = skin.JointNodeIndices[index++];
            if (value.ValueKind != JsonValueKind.String || value.GetString() is not { } name ||
                (uint)node >= (uint)scene.Nodes.Count || !nodes.Add(node) || !joints.TryAdd(name, node)) return false;
        }
        foreach (var (name, _) in BiologistHierarchy)
            if (!joints.ContainsKey(name)) return false;
        return true;
    }

    /// <summary>Requires each measured mesh once, bound to the same rig, with its authored accessory influences.</summary>
    /// <param name="scene">The complete candidate scene.</param><param name="joints">Resolved global joint identities.</param>
    /// <param name="reachable">Nodes instantiated by the scene rather than merely retained in its document.</param>
    /// <param name="cancellationToken">Cancels instance and indexed influence traversal.</param>
    /// <returns>Whether mesh identities, instances and indexed accessory weights agree with the measured source.</returns>
    private static bool MatchesMeshes(ModelDocument scene, IReadOnlyDictionary<string, int> joints, HashSet<int> reachable,
        CancellationToken cancellationToken)
    {
        var meshIndices = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < scene.Meshes.Count; index++)
            if (!meshIndices.TryAdd(scene.Meshes[index].Name, index)) return false;
        var instances = new int[scene.Meshes.Count];
        for (var index = 0; index < scene.Nodes.Count; index++)
        {
            if ((index & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            var node = scene.Nodes[index];
            if (node.MeshIndex is not { } mesh) continue;
            if ((uint)mesh >= (uint)instances.Length || node.SkinIndex != 0 || !reachable.Contains(index) ||
                ++instances[mesh] != 1) return false;
        }
        foreach (var (name, joint) in BiologistMeshes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!meshIndices.TryGetValue(name, out var index) || instances[index] != 1) return false;
            var mesh = scene.Meshes[index];
            if (mesh.Primitives.Count == 0) return false;
            foreach (var primitive in mesh.Primitives)
                if (!MatchesInfluences(primitive, scene.Skins[0], joint is null ? null : joints[joint], cancellationToken)) return false;
        }
        return true;
    }

    /// <summary>Checks every indexed vertex's positive palette lanes without depending on vertex counts or lane order.</summary>
    /// <param name="primitive">The original indexed source primitive.</param><param name="skin">Its unique bound palette.</param>
    /// <param name="requiredJoint">The measured accessory joint, or null for the body whose influences may use the whole rig.</param>
    /// <param name="cancellationToken">Cancels before a primitive and periodically during index and lane traversal.</param>
    /// <returns>Whether every indexed vertex has valid positive influences and each accessory follows its measured joint.</returns>
    private static bool MatchesInfluences(ScenePrimitive primitive, SceneSkin skin, int? requiredJoint,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (primitive.Indices.Count == 0 || primitive.SkinInfluences is not { } influences ||
            influences.InfluencesPerVertex <= 0 ||
            (long)primitive.Vertices.Count * influences.InfluencesPerVertex != influences.Weights.Count ||
            influences.Weights.Count != influences.JointIndices.Count) return false;
        for (var index = 0; index < primitive.Indices.Count; index++)
        {
            if ((index & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            var vertex = primitive.Indices[index];
            if ((uint)vertex >= (uint)primitive.Vertices.Count) return false;
            var offset = vertex * influences.InfluencesPerVertex;
            var positive = false;
            for (var lane = 0; lane < influences.InfluencesPerVertex; lane++)
            {
                if ((lane & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
                var weight = influences.Weights[offset + lane];
                if (!float.IsFinite(weight) || weight < 0) return false;
                if (weight == 0) continue;
                var paletteIndex = influences.JointIndices[offset + lane];
                if ((uint)paletteIndex >= (uint)skin.JointNodeIndices.Count ||
                    requiredJoint is { } expected && skin.JointNodeIndices[paletteIndex] != expected) return false;
                positive = true;
            }
            if (!positive) return false;
        }
        return true;
    }

    /// <summary>Builds unambiguous parent indices and rejects cycles before nearest-joint ancestry is inspected.</summary>
    /// <param name="scene">The complete normalized hierarchy.</param>
    /// <param name="cancellationToken">Cancels edge collection and parent-chain validation.</param>
    /// <returns>Parents, or null for invalid references or ancestry.</returns>
    private static int[]? Parents(ModelDocument scene, CancellationToken cancellationToken)
    {
        var parents = Enumerable.Repeat(-1, scene.Nodes.Count).ToArray();
        for (var parent = 0; parent < scene.Nodes.Count; parent++)
        {
            if ((parent & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            foreach (var child in scene.Nodes[parent].Children)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if ((uint)child >= (uint)parents.Length || parents[child] != -1) return null;
                parents[child] = parent;
            }
        }
        var state = new byte[parents.Length];
        for (var index = 0; index < parents.Length; index++)
        {
            if ((index & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            var node = index;
            while (node >= 0 && state[node] == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                state[node] = 1; node = parents[node];
            }
            if (node >= 0 && state[node] == 1) return null;
            node = index;
            while (node >= 0 && state[node] == 1)
            {
                cancellationToken.ThrowIfCancellationRequested();
                state[node] = 2; node = parents[node];
            }
        }
        return parents;
    }

    /// <summary>Collects explicit hierarchy descendants for scene membership or the measured head subtree.</summary>
    /// <param name="scene">The validated acyclic hierarchy.</param><param name="roots">Explicit starting node indices.</param>
    /// <param name="cancellationToken">Cancels hierarchy traversal before each expansion.</param>
    /// <returns>Distinct descendants including roots, or null for an invalid root reference.</returns>
    private static HashSet<int>? Descendants(ModelDocument scene, IEnumerable<int> roots, CancellationToken cancellationToken)
    {
        var visited = new HashSet<int>();
        var pending = new Stack<int>(roots);
        while (pending.TryPop(out var node))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if ((uint)node >= (uint)scene.Nodes.Count) return null;
            if (!visited.Add(node)) continue;
            foreach (var child in scene.Nodes[node].Children) pending.Push(child);
        }
        return visited;
    }
}
