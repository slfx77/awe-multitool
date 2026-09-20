using System.Text.Json;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Restores legacy matrix tracks or validates AWE aliases of Shared's already imported matrix tracks.</summary>
internal static class AweGlbMatrixAnimationReader
{
    /// <summary>Attaches source-indexed matrix tracks or appends matrix-only clips without changing existing channel identities.</summary>
    /// <param name="imported">The shared import, including restored source clip order when canonical matrix metadata exists.</param>
    /// <param name="root">The borrowed JSON root of the same admitted GLB.</param>
    /// <param name="completeGlb">The complete original GLB; matrix accessors must use its embedded BIN chunk.</param>
    /// <param name="token">Cancellation during metadata validation and bounded key copying.</param>
    /// <returns>The original animation collection when no legacy protocol exists, otherwise the restored ordered clips.</returns>
    /// <exception cref="InvalidDataException">Known metadata, identities, keys, or accessor ranges are contradictory or malformed.</exception>
    /// <exception cref="NotSupportedException">The protocol revision or sidecar buffer representation is unsupported.</exception>
    /// <remarks>The caller converts matrix-target nodes to exact raw-matrix nodes and runs SceneValidation after assembling
    /// its node/material adapters. Keys are absolute authored local matrices; no bind or first-key rebasing occurs.</remarks>
    internal static IReadOnlyList<SceneAnimation> Read(SceneDocument imported, JsonElement root,
        ReadOnlyMemory<byte> completeGlb, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(imported);
        token.ThrowIfCancellationRequested();
        if (root.ValueKind != JsonValueKind.Object) throw Invalid("GLB root is not an object");
        if (!root.TryGetProperty("extras", out var extras) || extras.ValueKind != JsonValueKind.Object ||
            !extras.TryGetProperty("aweMatrixAnimations", out var metadata)) return imported.Animations;
        UniqueObject(extras);
        UniqueObject(metadata);
        if (Integer(metadata, "version") != 1)
            throw new NotSupportedException("Only aweMatrixAnimations version 1 is supported.");
        var clips = Array(metadata, "clips");
        if (extras.TryGetProperty("multitoolMatrixAnimations", out var canonical))
        {
            AweGlbMatrixAliasValidator.Validate(imported, canonical, metadata, token);
            return imported.Animations;
        }
        var result = imported.Animations.ToList();
        var names = new HashSet<string>(StringComparer.Ordinal);
        var standardNames = imported.Animations.Select(static clip => clip.Name).ToHashSet(StringComparer.Ordinal);
        var reader = clips.GetArrayLength() == 0 ? null : new AweGlbMatrixAccessorReader(root, completeGlb, cancellationToken: token);
        foreach (var clip in clips.EnumerateArray())
        {
            token.ThrowIfCancellationRequested();
            UniqueObject(clip);
            var name = Text(clip, "name");
            if (name.Length == 0 || !names.Add(name)) throw Invalid("matrix clip names must be nonempty and unique");
            if (!clip.TryGetProperty("duration", out var durationValue) || durationValue.ValueKind != JsonValueKind.Number ||
                !durationValue.TryGetSingle(out var duration) || !float.IsFinite(duration) || duration < 0)
                throw Invalid($"clip '{name}' has an invalid duration");
            SceneAnimation? standard = null;
            int? standardIndex = null;
            if (clip.TryGetProperty("animation", out _))
            {
                var index = Integer(clip, "animation");
                if ((uint)index >= (uint)imported.Animations.Count || imported.Animations[index].Name != name)
                    throw Invalid($"clip '{name}' does not identify the declared standard animation");
                standardIndex = index;
                standard = imported.Animations[index];
            }
            else if (standardNames.Contains(name)) throw Invalid($"matrix-only clip '{name}' collides with a standard animation");
            var tracks = Array(clip, "tracks");
            if (tracks.GetArrayLength() == 0) throw Invalid($"clip '{name}' has no matrix tracks");
            var matrices = standard?.MatrixTracks.ToList() ?? [];
            var targets = matrices.Select(static track => track.NodeIndex).ToHashSet();
            var transformTargets = standard?.TransformTracks.Select(static track => track.NodeIndex).ToHashSet() ?? [];
            foreach (var track in tracks.EnumerateArray())
            {
                token.ThrowIfCancellationRequested();
                UniqueObject(track);
                var node = Integer(track, "node");
                if ((uint)node >= (uint)imported.Nodes.Count || !targets.Add(node))
                    throw Invalid($"clip '{name}' has an invalid or duplicate matrix target {node}");
                if (transformTargets.Contains(node))
                    throw Invalid($"clip '{name}' targets node {node} with both TRS and matrix channels");
                var interpolation = Text(track, "interpolation") switch
                {
                    "STEP_NEXT" => SceneMatrixInterpolation.NextKey,
                    "LINEAR" => SceneMatrixInterpolation.LinearExtrapolatedEnd,
                    _ => throw Invalid($"clip '{name}' has unsupported matrix interpolation")
                };
                matrices.Add(reader!.Read(node, Integer(track, "input"), Integer(track, "output"), interpolation));
            }
            var restored = new SceneAnimation(name, standard?.MorphTracks ?? [], standard?.ExtrasJson,
                standard?.TransformTracks, matrices, duration, standard?.TransformBases);
            if (standardIndex is { } targetIndex) result[targetIndex] = restored;
            else result.Add(restored);
        }
        token.ThrowIfCancellationRequested();
        return result.AsReadOnly();
    }

    /// <summary>Rejects duplicate protocol fields before any GetProperty call could silently choose a later value.</summary>
    private static void UniqueObject(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object) throw Invalid("protocol entries must be objects");
        var fields = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in value.EnumerateObject().Select(static member => member.Name))
        {
            if (fields.Add(name)) continue;
            throw Invalid($"duplicate field '{name}'");
        }
    }

    /// <summary>Reads a bounded required protocol array without copying its JSON entries.</summary>
    private static JsonElement Array(JsonElement owner, string name)
    {
        if (!owner.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array || value.GetArrayLength() > 65536)
            throw Invalid($"'{name}' must be an array within the 65,536-entry limit");
        return value;
    }

    /// <summary>Reads one required exact source string without localization or normalization.</summary>
    private static string Text(JsonElement owner, string name)
    {
        if (!owner.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
            throw Invalid($"'{name}' must be a string");
        return value.GetString()!;
    }

    /// <summary>Reads an exact nonnegative integer identity or revision.</summary>
    private static int Integer(JsonElement owner, string name)
    {
        if (!owner.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number ||
            !value.TryGetInt32(out var result) || result < 0) throw Invalid($"'{name}' must be a nonnegative integer");
        return result;
    }

    /// <summary>Creates a consistent malformed-sidecar diagnostic.</summary>
    private static InvalidDataException Invalid(string detail) => new($"Invalid aweMatrixAnimations: {detail}.");
}
