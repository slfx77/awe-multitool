// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Text.Json;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Resolves display axes for independently captured SpongeBob actors without changing model coordinates.</summary>
/// <remarks>The exact consumed source digest qualifies a character role, not anatomy, gaze or an idle clip.
/// The BFBB atlas/world geometry and EOM native capture establish positive Z as these exact samples' facial front.
/// Other sources retain their existing framing. Composition admission follows the unique original base placement.</remarks>
internal static class ModelSourceFacing
{
    /// <summary>Versions the source-qualified display policy in model thumbnail identities.</summary>
    internal const string Profile = "awe-sb-source-qualified-character-positive-z-v4";

    /// <summary>Invalidates only the exact EOM actor artwork whose studio key now lights its measured front.</summary>
    internal const string ThumbnailLightProfile = "awe-eom-portrait-front-studio-key-v1";
    private const string EmployeeSpongeBobSource = "a1be9efc1424332c27e4631019fed61006f6bfc058e755f5afa21d20b3cb0877";
    private const string SpongeBobSource = "27fccfd74e8c26097cf6c3b9a87bc06108760a1de6f9c3ddfe47823b99b3bf65";

    /// <summary>Places the initial studio key on the measured EOM actor's facial side without changing its materials.</summary>
    /// <param name="scene">The normalized source whose original digest and axes qualify the measured front.</param>
    /// <returns>A surface-to-light direction, or null to retain Shared's existing default for every other source.</returns>
    /// <remarks>This retains the existing side/elevation proportions; it does not reconstruct original game lighting.
    /// Viewer and portrait artwork share this direction; callers provide their intensity and ambient recipe.</remarks>
    internal static Vector3? ResolvePreviewLightDirection(ModelDocument scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (scene.SourceFormat is not ("Granny1" or "awt.grn") ||
            scene.SourceProvenance?.Sha256 != EmployeeSpongeBobSource || Resolve(scene) is not { } axes)
        {
            return null;
        }
        return axes.Facing * 0.6f + axes.Up * 0.8f + Vector3.Cross(axes.Facing, axes.Up) * 0.4f;
    }

    /// <summary>Uses the measured positive-Z facial front only for the exact actor under its declared normalized basis.</summary>
    /// <param name="scene">The already prepared immutable scene with same-read source provenance.</param>
    /// <returns>Qualified character front/up, or null to retain the existing unqualified fallback.</returns>
    internal static (Vector3 Facing, Vector3 Up)? Resolve(ModelDocument scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (scene.SourceBasis is not { NormalizedByReader: true, Up: { } up, Forward: { } basisForward } ||
            up != Vector3.UnitY || basisForward != Vector3.UnitZ)
        {
            return null;
        }
        var standalone = scene.SourceFormat switch
        {
            "Granny2" or "awt.gr2" => scene.SourceProvenance?.Sha256 == SpongeBobSource,
            "Granny1" or "awt.grn" => scene.SourceProvenance?.Sha256 == EmployeeSpongeBobSource,
            _ => false
        };
        return standalone || HasQualifiedBase(scene) ? (basisForward, up) : null;
    }

    /// <summary>Requires existing two-source outfit metadata and an untransformed, uniquely identified base placement.</summary>
    private static bool HasQualifiedBase(ModelDocument scene)
    {
        if (scene.SourceFormat != "awt.bfbb.appearance" || scene.ExtrasJson is not { } json)
        {
            return false;
        }
        // ModelDocument already admits only valid object-shaped JSON. Unknown composition shapes below are a fallback.
        using var metadata = JsonDocument.Parse(json);
        var root = metadata.RootElement;
        // The retained reader may replace only the outer asset identity; original base/outfit identities remain below.
        if (!Property(root, "aweBfbbOutfitBinding", out var binding) ||
            !Number(binding, "version", out var bindingVersion) || bindingVersion != 1 ||
            !Text(binding, "policy", "ascii-authored-name-map-source-inverse-times-base-world") ||
            !Property(binding, "selectionIdentity", out var selectionIdentity) || selectionIdentity.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(selectionIdentity.GetString()) ||
            !Property(root, "multitoolComposition", out var composition) ||
            !Number(composition, "version", out var version) || version != 2 ||
            !Property(composition, "sources", out var sources) || sources.ValueKind != JsonValueKind.Array || sources.GetArrayLength() != 2 ||
            !Property(composition, "placements", out var placements) || placements.ValueKind != JsonValueKind.Array || placements.GetArrayLength() != 2)
        {
            return false;
        }
        JsonElement? basePlacement = null;
        JsonElement? outfitPlacement = null;
        foreach (var placement in placements.EnumerateArray())
        {
            if (Text(placement, "identity", "base") && basePlacement is null)
            {
                basePlacement = placement;
            }
            else if (Text(placement, "identity", "outfit") && outfitPlacement is null)
            {
                outfitPlacement = placement;
            }
            else
            {
                return false;
            }
        }
        if (basePlacement is not { } actor || outfitPlacement is not { } outfit ||
            !Number(actor, "source", out var sourceIndex) || (uint)sourceIndex >= 2 ||
            !Number(outfit, "source", out var outfitIndex) || (uint)outfitIndex >= 2 || sourceIndex == outfitIndex)
        {
            return false;
        }
        var source = sources[sourceIndex];
        return MatchesBaseSource(binding, source, sources[outfitIndex]) && HasIdentityPlacement(scene, actor);
    }

    /// <summary>Matches the original base digest and both separately retained source identities.</summary>
    private static bool MatchesBaseSource(JsonElement binding, JsonElement source, JsonElement outfit) =>
        Property(source, "sourceProvenance", out var provenance) && Text(provenance, "sha256", SpongeBobSource) &&
        Property(source, "sourceIdentity", out var identity) && identity.ValueKind == JsonValueKind.String &&
        Text(binding, "baseSource", identity.GetString()) &&
        Property(outfit, "sourceIdentity", out var outfitIdentity) && outfitIdentity.ValueKind == JsonValueKind.String &&
        Text(binding, "outfitSource", outfitIdentity.GetString()) &&
        (Text(source, "sourceFormat", "Granny2") || Text(source, "sourceFormat", "awt.gr2"));

    /// <summary>Requires the selected base scene's actual identity wrappers to point inside its retained node range.</summary>
    private static bool HasIdentityPlacement(ModelDocument scene, JsonElement actor)
    {
        if (!Range(actor, "nodes", scene.Nodes.Count, out var nodeStart, out var nodeCount) ||
            !Range(actor, "scenes", scene.Scenes.Count, out var sceneStart, out var sceneCount) ||
            !Number(actor, "selectedScene", out var selectedScene) || (uint)selectedScene >= (uint)sceneCount)
        {
            return false;
        }
        var roots = scene.Scenes[sceneStart + selectedScene].RootNodeIndices;
        if (roots.Count == 0)
        {
            return false;
        }
        foreach (var index in roots)
        {
            if ((uint)index >= (uint)scene.Nodes.Count)
            {
                return false;
            }
            var wrapper = scene.Nodes[index];
            if (wrapper.Name != "base" || wrapper.LocalTransform != Matrix4x4.Identity || wrapper.Children.Count != 1 ||
                wrapper.Children[0] < nodeStart || wrapper.Children[0] - nodeStart >= nodeCount)
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>Reads only an object member; malformed shape never creates display authority.</summary>
    private static bool Property(JsonElement owner, string name, out JsonElement value)
    {
        value = default;
        return owner.ValueKind == JsonValueKind.Object && owner.TryGetProperty(name, out value);
    }

    /// <summary>Matches an explicit nonempty identity or policy without filename inference.</summary>
    private static bool Text(JsonElement owner, string name, string? expected) =>
        !string.IsNullOrEmpty(expected) && Property(owner, name, out var value) &&
        value.ValueKind == JsonValueKind.String && value.GetString() == expected;

    /// <summary>Reads a bounded integer without coercing malformed metadata.</summary>
    private static bool Number(JsonElement owner, string name, out int value)
    {
        value = 0;
        return Property(owner, name, out var item) && item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out value);
    }

    /// <summary>Validates one nonempty source range against its actual retained document collection.</summary>
    private static bool Range(JsonElement placement, string name, int limit, out int start, out int count)
    {
        start = count = 0;
        return Property(placement, "ranges", out var ranges) && Property(ranges, name, out var range) &&
            range.ValueKind == JsonValueKind.Array && range.GetArrayLength() == 2 &&
            range[0].ValueKind == JsonValueKind.Number && range[0].TryGetInt32(out start) &&
            range[1].ValueKind == JsonValueKind.Number && range[1].TryGetInt32(out count) &&
            start >= 0 && count > 0 && start <= limit && count <= limit - start;
    }
}
