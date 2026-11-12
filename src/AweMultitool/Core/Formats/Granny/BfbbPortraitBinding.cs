// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Text.Json;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Frames the original BFBB sponge face and dressed torso from authored positive skin influences.</summary>
/// <remarks>The face occupies the sponge torso. The measured head chain includes its mouth; neck and spine
/// retain the collar and outfit. This selects camera bounds only: every body, outfit and limb remains rendered.
/// No numbered control is interpreted as an eye, mouth landmark or gaze channel.</remarks>
internal static class BfbbPortraitBinding
{
    /// <summary>Invalidates only original-qualified BFBB artwork when its measured camera region changes.</summary>
    internal const string Profile = "awe-bfbb-authored-face-torso-v1";

    // Original SB_Model.GR2 SHA27fccfd7...; the complete authored 59-joint hierarchy was inspected through
    // mesh dump at ba5425a / Shared f8aba1f9. Names, never generated scene labels, locate these source joints.
    private static readonly (string Name, int Parent)[] Rig =
    [
        ("Bip01", -1), ("Bip01 Pelvis", 0), ("Bip01 Spine", 1),
        ("Bip01 R Clavicle", 2), ("Bip01 R UpperArm", 3), ("Bip01 R Forearm", 4),
        ("Bip01 R Hand", 5), ("Bip01 R Finger3", 6), ("Bip01 R Finger31", 7), ("Dummy10", 8),
        ("Bip01 R Finger2", 6), ("Bip01 R Finger21", 10), ("Dummy08", 11),
        ("Bip01 R Finger1", 6), ("Bip01 R Finger11", 13), ("Dummy06", 14),
        ("Bip01 R Finger0", 6), ("Bip01 R Finger01", 16), ("Dummy01", 17),
        ("Bip01 Neck", 2), ("Bip01 L Clavicle", 19), ("Bip01 L UpperArm", 20),
        ("Bip01 L Forearm", 21), ("Bip01 L Hand", 22),
        ("Bip01 L Finger3", 23), ("Bip01 L Finger31", 24), ("Dummy11", 25),
        ("Bip01 L Finger2", 23), ("Bip01 L Finger21", 27), ("Dummy09", 28),
        ("Bip01 L Finger1", 23), ("Bip01 L Finger11", 30), ("Dummy07", 31),
        ("Bip01 L Finger0", 23), ("Bip01 L Finger01", 33), ("Dummy02", 34),
        ("Bip01 Head", 19), ("Hat", 36), ("Bip01 Ponytail1Nub", 37),
        ("Box09", 36), ("Box08", 36), ("Box07", 36), ("Box02", 36), ("Box01", 36),
        ("Box05", 36), ("Dummy05", 36),
        ("Bip01 R Thigh", 2), ("Bip01 R Calf", 46), ("Bip01 R Foot", 47),
        ("Bip01 R Toe0", 48), ("Bip01 R Toe01", 49), ("Dummy03", 50),
        ("Bip01 L Thigh", 2), ("Bip01 L Calf", 52), ("Bip01 L Foot", 53),
        ("Bip01 L Toe0", 54), ("Bip01 L Toe01", 55), ("Dummy04", 56), ("Bip01 Footsteps", 0)
    ];

    /// <summary>Versions only the exact actor already qualified for source-facing display, without decoding its rig.</summary>
    internal static bool IsCandidate(ModelDocument scene) =>
        (scene.SourceFormat is "Granny2" or "awt.gr2" or "awt.bfbb.appearance") &&
        ModelSourceFacing.Resolve(scene) is not null;

    /// <summary>Resolves the complete measured base rig in standalone or retained two-source outfit composition.</summary>
    /// <param name="scene">The complete immutable appearance, never a head-only replacement document.</param>
    /// <param name="token">Cancellation while validating source mapping, authored palette and ancestry.</param>
    /// <returns>The exact face/torso joint identities, or null for unrelated source bytes.</returns>
    /// <exception cref="InvalidDataException">A qualified source has inconsistent composition, palette or ancestry.</exception>
    internal static int[]? ResolveNodes(ModelDocument scene, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(scene);
        token.ThrowIfCancellationRequested();
        if (!IsCandidate(scene)) return null;
        var (skinIndex, nodeStart, nodeCount) = BaseRange(scene);
        var skin = scene.Skins[skinIndex];
        if (skin.JointNodeIndices.Count != Rig.Length || skin.ExtrasJson is null)
            throw Invalid("The original base palette is incomplete.");
        using var metadata = JsonDocument.Parse(skin.ExtrasJson);
        if (!metadata.RootElement.TryGetProperty("aweJointNames", out var names) ||
            names.ValueKind != JsonValueKind.Array || names.GetArrayLength() != Rig.Length)
            throw Invalid("The original authored palette names are incomplete.");
        var byName = new Dictionary<string, int>(StringComparer.Ordinal);
        var palette = new HashSet<int>();
        var ordinal = 0;
        foreach (var value in names.EnumerateArray())
        {
            token.ThrowIfCancellationRequested();
            var node = skin.JointNodeIndices[ordinal++];
            if (value.ValueKind != JsonValueKind.String || value.GetString() is not { } name ||
                node < nodeStart || node - nodeStart >= nodeCount || !palette.Add(node) || !byName.TryAdd(name, node))
                throw Invalid("Authored names and base node identities must be distinct and in range.");
        }
        var joints = new int[Rig.Length];
        for (var index = 0; index < Rig.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            if (!byName.TryGetValue(Rig[index].Name, out joints[index]))
                throw Invalid("The authored base rig differs from the measured source.");
        }
        var parents = new int[scene.Nodes.Count];
        Array.Fill(parents, -1);
        for (var parent = 0; parent < scene.Nodes.Count; parent++)
        {
            token.ThrowIfCancellationRequested();
            foreach (var child in scene.Nodes[parent].Children)
            {
                if ((uint)child >= (uint)parents.Length || parents[child] != -1 || parent == child)
                    throw Invalid("The composed hierarchy is not an unambiguous forest.");
                parents[child] = parent;
            }
        }
        for (var index = 0; index < joints.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var parent = parents[joints[index]];
            var hops = 0;
            while (parent >= 0 && !palette.Contains(parent))
            {
                token.ThrowIfCancellationRequested();
                if (++hops > parents.Length) throw Invalid("The base ancestry is cyclic.");
                parent = parents[parent];
            }
            if (parent != (Rig[index].Parent < 0 ? -1 : joints[Rig[index].Parent]))
                throw Invalid("The authored parent relationships differ from the measured source.");
        }
        // The composer binds the outfit to the original base joints. A different driving skeleton cannot
        // silently lose its outfit contribution to this region even if the outer metadata was retained.
        for (var index = 0; index < scene.Skins.Count; index++)
            if (index != skinIndex)
                foreach (var joint in scene.Skins[index].JointNodeIndices)
                {
                    token.ThrowIfCancellationRequested();
                    if (!palette.Contains(joint)) throw Invalid("The outfit does not retain its base-joint binding.");
                }
        return [joints[2], joints[19], .. joints.AsSpan(36, 10).ToArray()];
    }

    /// <summary>Uses existing composition ranges after the source-facing resolver has verified the original base.</summary>
    private static (int Skin, int NodeStart, int NodeCount) BaseRange(ModelDocument scene)
    {
        if (scene.SourceFormat != "awt.bfbb.appearance")
        {
            if (scene.Skins.Count != 1) throw Invalid("A standalone base must have its original single palette.");
            return (0, 0, scene.Nodes.Count);
        }
        if (scene.Skins.Count != 2) throw Invalid("The retained appearance must contain base and outfit palettes.");
        using var metadata = JsonDocument.Parse(scene.ExtrasJson!);
        foreach (var placement in metadata.RootElement.GetProperty("multitoolComposition").GetProperty("placements").EnumerateArray())
        {
            if (placement.GetProperty("identity").GetString() != "base") continue;
            var ranges = placement.GetProperty("ranges");
            if (!Range(ranges, "skins", scene.Skins.Count, out var skin, out var skins) || skins != 1 ||
                !Range(ranges, "nodes", scene.Nodes.Count, out var start, out var count))
                throw Invalid("The retained base skin/node ranges are invalid.");
            return (skin, start, count);
        }
        throw Invalid("The retained base placement is absent.");
    }

    /// <summary>Checks a positive retained half-open range without overflow or JSON type coercion.</summary>
    private static bool Range(JsonElement ranges, string name, int limit, out int start, out int count)
    {
        start = count = 0;
        return ranges.ValueKind == JsonValueKind.Object && ranges.TryGetProperty(name, out var range) &&
            range.ValueKind == JsonValueKind.Array && range.GetArrayLength() == 2 &&
            range[0].ValueKind == JsonValueKind.Number && range[0].TryGetInt32(out start) &&
            range[1].ValueKind == JsonValueKind.Number && range[1].TryGetInt32(out count) &&
            start >= 0 && count > 0 && start <= limit && count <= limit - start;
    }

    /// <summary>Centers the complete posed face/torso extent while preserving full-scene rendering and depth bounds.</summary>
    internal static (PortraitRegion Region, Vector3 Facing, Vector3 Up) MeasureFrame(ScenePoseWorkspace pose,
        IReadOnlyCollection<int> nodes, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(pose);
        var axes = ModelSourceFacing.Resolve(pose.Document) ?? throw Invalid("The source-facing profile is absent.");
        var bounds = PortraitRegion.FromPose(pose, Vector3.Zero, nodes, token).HeadAndShouldersBounds;
        return (PortraitRegion.FromPose(pose, bounds.Center, nodes, axes.Facing, axes.Up, token), axes.Facing, axes.Up);
    }

    /// <summary>Retains a stable source-specific diagnostic for inconsistent original-qualified metadata.</summary>
    private static InvalidDataException Invalid(string message) => new("BFBB portrait region: " + message);
}
