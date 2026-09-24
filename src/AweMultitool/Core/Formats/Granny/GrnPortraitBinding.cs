using System.Numerics;
using System.Text.Json;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Resolves authored Granny facial and shoulder joints for portraits of the corresponding normalized scene.</summary>
/// <remarks>Names come from the source object-reference tables, never filenames or generated bone labels.
/// The caller owns pose selection, appearance, source lifetime and serialized evaluation.</remarks>
internal sealed class GrnPortraitBinding
{
    private static readonly string[] RequiredNames =
    [
        "Bip01 Head", "Bip01 Neck", "Bip01 Spine", "left-eyelid01", "right-eyelid", "upper-lip", "lower-lip",
        "Bip01 L Clavicle", "Bip01 R Clavicle", "Bip01 L UpperArm", "Bip01 R UpperArm"
    ];

    private readonly ModelDocument _scene;
    private readonly Dictionary<string, int> _joints;

    /// <summary>Retains privately resolved semantic indices and their exact immutable scene.</summary>
    /// <param name="scene">The normalized document whose indices are used by this binding.</param>
    /// <param name="joints">Privately owned authored-name to joint-node mapping.</param>
    /// <param name="regionNodes">Privately owned facial/head and selected shoulder joint indices used for framing.</param>
    private GrnPortraitBinding(ModelDocument scene, Dictionary<string, int> joints, int[] regionNodes)
    {
        _scene = scene;
        _joints = joints;
        RegionNodeIndices = Array.AsReadOnly(regionNodes);
    }

    /// <summary>Gets exact facial/head and shoulder identities used to size the crop, excluding extended hair branches.</summary>
    /// <remarks>Hair remains in the rendered scene and full-depth bounds; long tips may extend beyond the face-centered crop.</remarks>
    internal IReadOnlyCollection<int> RegionNodeIndices { get; }

    /// <summary>Resolves available anatomical metadata after verifying model-to-scene joint and hierarchy correspondence.</summary>
    /// <param name="model">The original Granny model retaining authored names parallel to its skin palette.</param>
    /// <param name="scene">The normalized scene produced from that model without node or skin reindexing.</param>
    /// <returns>A binding for the complete supported anatomy, or null when the source has no such semantic metadata.</returns>
    /// <exception cref="InvalidDataException">Present names are malformed or ambiguous, the hierarchy contradicts them,
    /// or the normalized scene does not retain the model's indexed hierarchy and skin.</exception>
    internal static GrnPortraitBinding? TryCreate(LegacyModelDocument model, ModelDocument scene)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(scene);
        if (model.SourceKind != ModelSourceKind.Granny1 || model.Skins.Count != 1 ||
            model.Skins[0].JointNames is not { } names) return null;
        var skin = model.Skins[0];
        var joints = ResolveJoints(names, skin.JointNodeIndices);
        if (joints is null) return null;
        ValidateCorrespondence(model, scene);
        return Create(scene, joints);
    }

    /// <summary>Resolves the same anatomy directly from retained Granny 1 skin metadata without requiring a legacy model.</summary>
    /// <param name="scene">The directly prepared or adapted Granny 1 scene owning its indexed hierarchy and authored joint names.</param>
    /// <returns>A binding for complete supported anatomy, or null when the format or semantic metadata is unavailable.</returns>
    /// <exception cref="InvalidDataException">Present names are malformed or ambiguous, indices are invalid, or ancestry contradicts the anatomy.</exception>
    internal static GrnPortraitBinding? TryCreate(ModelDocument scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (scene.SourceFormat != "Granny1" || scene.Skins.Count != 1 ||
            scene.Skins[0].ExtrasJson is not { } extras) return null;
        using var metadata = JsonDocument.Parse(extras);
        if (!metadata.RootElement.TryGetProperty("aweJointNames", out var authored)) return null;
        var skin = scene.Skins[0];
        if (authored.ValueKind != JsonValueKind.Array || authored.GetArrayLength() != skin.JointNodeIndices.Count)
            throw new InvalidDataException("Granny portrait joint names must identify every skin palette entry.");
        var names = new string[authored.GetArrayLength()];
        var index = 0;
        foreach (var value in authored.EnumerateArray())
        {
            if (value.ValueKind != JsonValueKind.String)
                throw new InvalidDataException("Granny portrait joint names must be authored strings.");
            if ((uint)skin.JointNodeIndices[index] >= (uint)scene.Nodes.Count)
                throw new InvalidDataException("A portrait joint lies outside its normalized scene.");
            names[index++] = value.GetString()!;
        }
        var joints = ResolveJoints(names, skin.JointNodeIndices);
        return joints is null ? null : Create(scene, joints);
    }

    /// <summary>Validates authored palette names once for both direct and legacy scene entry points.</summary>
    /// <param name="names">The exact source names in skin palette order.</param>
    /// <param name="indices">The corresponding normalized joint node indices.</param>
    /// <returns>Owned semantic indices, or null when the complete supported anatomy is absent.</returns>
    /// <exception cref="InvalidDataException">Names are missing, malformed or duplicated within a present palette.</exception>
    private static Dictionary<string, int>? ResolveJoints(IReadOnlyList<string> names, IReadOnlyList<int> indices)
    {
        if (names.Count != indices.Count || names.Any(string.IsNullOrWhiteSpace))
            throw new InvalidDataException("Granny portrait joint names must identify every skin palette entry.");
        var joints = new Dictionary<string, int>(names.Count, StringComparer.Ordinal);
        for (var index = 0; index < names.Count; index++)
            if (!joints.TryAdd(names[index], indices[index]))
                throw new InvalidDataException("Granny portrait anatomy contains an ambiguous authored joint name.");
        return RequiredNames.Any(name => !joints.ContainsKey(name)) ? null : joints;
    }

    /// <summary>Validates the existing anatomical ancestry and selects the unchanged face and shoulder region.</summary>
    /// <param name="scene">The normalized hierarchy retained by the resulting binding.</param>
    /// <param name="joints">The complete privately owned authored anatomy map.</param>
    /// <returns>A binding to this exact scene with the existing extended-hair exclusion policy.</returns>
    /// <exception cref="InvalidDataException">The hierarchy is malformed or contradicts authored anatomy.</exception>
    private static GrnPortraitBinding Create(ModelDocument scene, Dictionary<string, int> joints)
    {
        var parents = Parents(scene);
        RequireDescendant(joints["Bip01 Neck"], joints["Bip01 Spine"], parents);
        RequireDescendant(joints["Bip01 Head"], joints["Bip01 Neck"], parents);
        foreach (var name in new[] { "left-eyelid01", "right-eyelid", "upper-lip", "lower-lip" })
            RequireDescendant(joints[name], joints["Bip01 Head"], parents);
        foreach (var side in new[] { "L", "R" })
        {
            RequireDescendant(joints[$"Bip01 {side} Clavicle"], joints["Bip01 Neck"], parents);
            RequireDescendant(joints[$"Bip01 {side} UpperArm"], joints[$"Bip01 {side} Clavicle"], parents);
        }

        var hair = joints.Where(pair => IsExtendedHair(pair.Key)).Select(pair => pair.Value).ToHashSet();
        var region = new HashSet<int>();
        var pending = new Stack<int>();
        pending.Push(joints["Bip01 Head"]);
        while (pending.TryPop(out var node))
        {
            if (hair.Contains(node)) continue;
            if (!region.Add(node)) continue;
            foreach (var child in scene.Nodes[node].Children) pending.Push(child);
        }
        foreach (var name in new[] { "Bip01 Neck", "Bip01 L Clavicle", "Bip01 R Clavicle", "Bip01 L UpperArm", "Bip01 R UpperArm" })
            region.Add(joints[name]);
        return new GrnPortraitBinding(scene, joints, region.Order().ToArray());
    }

    /// <summary>Identifies authored extended-hair branches that must not force a distant full-body portrait fit.</summary>
    /// <param name="name">An exact source joint name, independent of the generated scene labels.</param>
    /// <returns>Whether this is a hair or ponytail joint in the supported Granny anatomy.</returns>
    private static bool IsExtendedHair(string name) =>
        name.StartsWith("hair", StringComparison.Ordinal) || name.StartsWith("Bip01 Ponytail", StringComparison.Ordinal);

    /// <summary>Measures a facial-feature center, anatomical axes and all posed vertices in the resolved head-and-shoulders region.</summary>
    /// <param name="pose">A coherent published pose belonging to the exact bound scene, read without concurrent evaluation.</param>
    /// <param name="cancellationToken">Cancellation before measurement and during shared vertex enumeration.</param>
    /// <returns>The posed crop region, outward face direction and face-up direction.</returns>
    /// <exception cref="ArgumentException">The pose belongs to another scene.</exception>
    /// <exception cref="InvalidOperationException">The pose has not been evaluated.</exception>
    /// <exception cref="InvalidDataException">Anatomical axes are degenerate or point inward relative to the head anchor.</exception>
    internal (PortraitRegion Region, Vector3 Facing, Vector3 Up) MeasureFrame(ScenePoseWorkspace pose,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pose);
        cancellationToken.ThrowIfCancellationRequested();
        if (!ReferenceEquals(pose.Document, _scene))
            throw new ArgumentException("The portrait binding belongs to another source document.", nameof(pose));
        if (!pose.HasPose) throw new InvalidOperationException("Portrait measurement requires a published pose.");
        var world = pose.WorldMatrices.Span;
        var left = world[_joints["left-eyelid01"]].Translation;
        var right = world[_joints["right-eyelid"]].Translation;
        var eyes = left * 0.5f + right * 0.5f;
        var lips = world[_joints["upper-lip"]].Translation * 0.5f +
                   world[_joints["lower-lip"]].Translation * 0.5f;
        var anchor = eyes * 0.5f + lips * 0.5f;
        var up = Unit(eyes - lips);
        var facing = Unit(Vector3.Cross(Unit(left - right), up));
        var headToFace = Unit(anchor - world[_joints["Bip01 Head"]].Translation);
        if (Vector3.Dot(facing, headToFace) <= 0)
            throw new InvalidDataException("The authored portrait face axes point inward from the head.");
        return (PortraitRegion.FromPose(pose, anchor, RegionNodeIndices, facing, up, cancellationToken), facing, up);
    }

    /// <summary>Verifies that the shared adapter preserved every index and hierarchy edge required by the source skin.</summary>
    /// <param name="model">The source model.</param><param name="scene">The candidate normalized scene.</param>
    /// <exception cref="InvalidDataException">The scene's hierarchy or skin does not correspond to the model.</exception>
    private static void ValidateCorrespondence(LegacyModelDocument model, ModelDocument scene)
    {
        var skin = model.Skins[0];
        if (scene.Skins.Count != 1 || scene.Nodes.Count != model.Nodes.Count ||
            !skin.JointNodeIndices.SequenceEqual(scene.Skins[0].JointNodeIndices) ||
            !skin.InverseBindMatrices.SequenceEqual(scene.Skins[0].InverseBindMatrices))
            throw new InvalidDataException("The portrait scene does not preserve its source skin palette.");
        for (var node = 0; node < model.Nodes.Count; node++)
            if (!model.Nodes[node].ChildNodeIndices.SequenceEqual(scene.Nodes[node].Children) ||
                model.Nodes[node].MeshIndex != scene.Nodes[node].MeshIndex ||
                model.Nodes[node].SkinIndex != scene.Nodes[node].SkinIndex)
                throw new InvalidDataException("The portrait scene does not preserve its source node hierarchy.");
    }

    /// <summary>Builds parent indices while rejecting invalid references, repeated parents and cyclic anatomy.</summary>
    /// <param name="scene">The normalized scene.</param>
    /// <returns>One parent index per node, with minus one for roots.</returns>
    /// <exception cref="InvalidDataException">The hierarchy is not a valid forest.</exception>
    private static int[] Parents(ModelDocument scene)
    {
        var parents = new int[scene.Nodes.Count];
        Array.Fill(parents, -1);
        for (var parent = 0; parent < scene.Nodes.Count; parent++)
            foreach (var child in scene.Nodes[parent].Children)
            {
                if ((uint)child >= (uint)parents.Length || parents[child] != -1 || child == parent)
                    throw new InvalidDataException("The portrait hierarchy has an invalid or ambiguous parent.");
                parents[child] = parent;
            }
        var visited = new byte[parents.Length];
        for (var start = 0; start < parents.Length; start++)
        {
            var node = start;
            while (node >= 0 && visited[node] == 0) { visited[node] = 1; node = parents[node]; }
            if (node >= 0 && visited[node] == 1) throw new InvalidDataException("The portrait hierarchy contains a cycle.");
            node = start;
            while (node >= 0 && visited[node] == 1) { visited[node] = 2; node = parents[node]; }
        }
        return parents;
    }

    /// <summary>Rejects semantic names whose authored ancestry contradicts the supported anatomy.</summary>
    /// <param name="node">The named child.</param><param name="ancestor">The required named ancestor.</param>
    /// <param name="parents">The validated acyclic parent map.</param>
    /// <exception cref="InvalidDataException">The named child is not below the named ancestor.</exception>
    private static void RequireDescendant(int node, int ancestor, int[] parents)
    {
        if ((uint)node >= (uint)parents.Length || (uint)ancestor >= (uint)parents.Length)
            throw new InvalidDataException("A portrait joint lies outside its normalized scene.");
        for (var parent = parents[node]; parent >= 0; parent = parents[parent])
            if (parent == ancestor) return;
        throw new InvalidDataException("The authored portrait joints have incompatible ancestry.");
    }

    /// <summary>Normalizes finite nonzero semantic directions without overflowing intermediate float lengths.</summary>
    /// <param name="value">A direction derived from posed authored anchors.</param>
    /// <returns>A finite unit vector.</returns>
    /// <exception cref="InvalidDataException">The direction is nonfinite or degenerate.</exception>
    private static Vector3 Unit(Vector3 value)
    {
        var length = Math.Sqrt((double)value.X * value.X + (double)value.Y * value.Y + (double)value.Z * value.Z);
        if (!double.IsFinite(length) || length <= 1e-8)
            throw new InvalidDataException("The authored portrait anchors do not define a finite anatomical direction.");
        return new Vector3((float)(value.X / length), (float)(value.Y / length), (float)(value.Z / length));
    }
}
