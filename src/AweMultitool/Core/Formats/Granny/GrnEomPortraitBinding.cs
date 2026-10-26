// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Text.Json;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Frames the measured EOM SpongeBob's authored head subtree without inventing eye or lip landmarks.</summary>
/// <remarks>Only the exact source already qualified for facial front is admitted. The crop measures indexed posed
/// geometry carrying positive head-subtree influences; the complete actor remains rendered and supplies depth bounds.</remarks>
internal static class GrnEomPortraitBinding
{
    /// <summary>Resolves authored head descendants only for the independently qualified original EOM source.</summary>
    /// <param name="scene">The exact immutable normalized model and retained skin metadata.</param>
    /// <param name="token">Cancellation during bounded hierarchy admission.</param>
    /// <returns>Owned region node identities, or null for an unsupported source or absent semantic names.</returns>
    /// <exception cref="InvalidDataException">Present names, indices or hierarchy are ambiguous or inconsistent.</exception>
    internal static int[]? ResolveNodes(ModelDocument scene, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(scene);
        token.ThrowIfCancellationRequested();
        if (ModelPortraitBinding.GetSourceKind(scene) != ModelSourceKind.Granny1 || ModelSourceFacing.Resolve(scene) is null ||
            scene.Skins.Count != 1 || scene.Skins[0].ExtrasJson is not { } extras) return null;
        var skin = scene.Skins[0];
        using var metadata = JsonDocument.Parse(extras);
        if (!metadata.RootElement.TryGetProperty("aweJointNames", out var authored)) return null;
        if (authored.ValueKind != JsonValueKind.Array || authored.GetArrayLength() != skin.JointNodeIndices.Count)
            throw new InvalidDataException("EOM head-region names must identify every skin palette entry.");
        var joints = new Dictionary<string, int>(StringComparer.Ordinal);
        var ordinal = 0;
        foreach (var value in authored.EnumerateArray())
        {
            token.ThrowIfCancellationRequested();
            var node = skin.JointNodeIndices[ordinal++];
            if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()) ||
                (uint)node >= (uint)scene.Nodes.Count || !joints.TryAdd(value.GetString()!, node))
                throw new InvalidDataException("EOM head-region anatomy contains invalid or ambiguous authored names.");
        }
        if (!joints.TryGetValue("Bip01 Head", out var head) || !joints.TryGetValue("Bip01 Neck", out var neck) ||
            !joints.TryGetValue("Bip01 Spine", out var spine)) return null;
        var parents = new int[scene.Nodes.Count];
        Array.Fill(parents, -1);
        for (var parent = 0; parent < scene.Nodes.Count; parent++)
        {
            token.ThrowIfCancellationRequested();
            foreach (var child in scene.Nodes[parent].Children)
            {
                if ((uint)child >= (uint)parents.Length || parents[child] != -1 || child == parent)
                    throw new InvalidDataException("The EOM head-region hierarchy is not an unambiguous forest.");
                parents[child] = parent;
            }
        }
        if (AuthoredParent(head, skin, scene, parents) != neck || AuthoredParent(neck, skin, scene, parents) != spine)
            throw new InvalidDataException("The authored EOM head, neck and spine hierarchy differs from the measured source.");
        var region = new HashSet<int>();
        var pending = new Stack<int>();
        pending.Push(head);
        while (pending.TryPop(out var node))
        {
            token.ThrowIfCancellationRequested();
            if (!region.Add(node)) throw new InvalidDataException("The EOM head-region hierarchy is cyclic.");
            foreach (var child in scene.Nodes[node].Children) pending.Push(child);
        }
        // The existing Granny preparation inserts RT carriers between weighted scale/shear joints.
        // Only palette identities select vertex influences; carrier nodes are not additional anatomy.
        return region.Where(skin.JointNodeIndices.Contains).Order().ToArray();
    }

    /// <summary>Resolves one authored parent through either a direct joint or the producer's exact split RT carrier.</summary>
    /// <param name="node">The weighted skin joint whose immediate authored parent is required.</param>
    /// <param name="skin">The retained source-order palette.</param>
    /// <param name="scene">The immutable prepared hierarchy.</param>
    /// <param name="parents">The already validated single-parent map.</param>
    /// <returns>The immediate authored parent; unsupported carriers retain their non-joint identity and fail admission.</returns>
    private static int AuthoredParent(int node, SceneSkin skin, ModelDocument scene, int[] parents)
    {
        var parent = parents[node];
        if (skin.JointNodeIndices.Contains(parent)) return parent;
        var count = skin.JointNodeIndices.Count;
        if ((uint)parent < (uint)count && node == count + parent && skin.JointNodeIndices[parent] == node &&
            scene.Nodes[parent].Children.Count == 1 && scene.Nodes[parent].Children[0] == node)
            return parents[parent];
        return parent;
    }

    /// <summary>Centers the actual posed head-region bounds and retains its oriented indexed geometry extent.</summary>
    /// <param name="pose">The published pose used for capture, including any explicitly selected clip.</param>
    /// <param name="nodes">The authored region resolved from this same document.</param>
    /// <param name="token">Cancellation during indexed geometry measurement.</param>
    /// <returns>The head-region crop and independently qualified source-facing axes.</returns>
    /// <exception cref="InvalidDataException">The source-facing profile or indexed region is unavailable.</exception>
    internal static (PortraitRegion Region, Vector3 Facing, Vector3 Up) MeasureFrame(ScenePoseWorkspace pose,
        IReadOnlyCollection<int> nodes, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(pose);
        var axes = ModelSourceFacing.Resolve(pose.Document) ??
            throw new InvalidDataException("The EOM head-region crop requires its qualified source-facing profile.");
        // This is a head-region center, not an invented eye/mouth anchor or a fraction of whole-body height.
        var bounds = PortraitRegion.FromPose(pose, Vector3.Zero, nodes, token).HeadAndShouldersBounds;
        return (PortraitRegion.FromPose(pose, bounds.Center, nodes, axes.Facing, axes.Up, token), axes.Facing, axes.Up);
    }
}
