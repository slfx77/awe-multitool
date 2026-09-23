using System.Text.Json;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Checks legacy matrix aliases against canonical tracks without reading their binary accessors twice.</summary>
internal static class AweGlbMatrixAliasValidator
{
    /// <summary>Requires a complete, unambiguous alias for each canonical matrix clip while retaining the imported clips.</summary>
    /// <param name="imported">The validated Shared scene with canonical source clip order and owned matrix keys.</param>
    /// <param name="canonical">The root's versioned multitoolMatrixAnimations declaration.</param>
    /// <param name="aliases">The root's versioned aweMatrixAnimations declaration.</param>
    /// <param name="token">Cancellation during every bounded metadata scan.</param>
    /// <exception cref="InvalidDataException">A clip, track, duration, reference or repeated field contradicts the canonical declaration.</exception>
    /// <exception cref="NotSupportedException">A revision or semantic field cannot be represented by the legacy alias protocol.</exception>
    /// <remarks>Legacy animation indices address standard glTF animations, whereas canonical clip indices address
    /// the restored source collection. Comparing the declarations preserves that distinction even when a matrix-only
    /// or presentation-only clip precedes a standard animation. Auxiliary storage is proportional to clip and track
    /// counts; no matrix or time buffers are copied.</remarks>
    internal static void Validate(SceneDocument imported, JsonElement canonical, JsonElement aliases,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Fields(canonical, ["version", "clips"], token);
        Fields(aliases, ["version", "clips"], token);
        if (Integer(canonical, "version") != 1 || Integer(aliases, "version") != 1)
            throw new NotSupportedException("Canonical and legacy matrix aliases require protocol version 1.");
        var canonicalClips = Array(canonical, "clips");
        var aliasClips = Array(aliases, "clips");
        if (canonicalClips.GetArrayLength() == 0 || canonicalClips.GetArrayLength() != aliasClips.GetArrayLength())
            throw Invalid("the matrix clip collections differ");

        var standardNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var animation in imported.Animations)
        {
            token.ThrowIfCancellationRequested();
            if (animation.TransformTracks.Count > 0 || animation.MorphTracks.Count > 0)
                standardNames.Add(animation.Name);
        }
        var byName = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        var sourceIndices = new HashSet<int>();
        var standardIndices = new HashSet<int>();
        foreach (var clip in canonicalClips.EnumerateArray())
        {
            token.ThrowIfCancellationRequested();
            Fields(clip, ["clip", "name", "duration", "animation", "extras", "tracks"], token);
            var name = Text(clip, "name");
            var sourceIndex = Integer(clip, "clip");
            if (name.Length == 0 || !byName.TryAdd(name, clip))
                throw Invalid("canonical matrix names cannot be empty or duplicated when legacy aliases are present");
            if ((uint)sourceIndex >= (uint)imported.Animations.Count || !sourceIndices.Add(sourceIndex))
                throw Invalid($"clip '{name}' has an invalid or repeated canonical source index");
            var restored = imported.Animations[sourceIndex];
#pragma warning disable S1244 // These are redundant authored protocol values; accepting approximate equality would hide a conflict.
            if (restored.Name != name || restored.DurationSeconds is not { } duration || !Duration(clip).Equals(duration))
                throw Invalid($"clip '{name}' does not identify its restored canonical animation");
#pragma warning restore S1244
            if (OptionalAnimation(clip) is { } standardIndex)
            {
                if (!standardIndices.Add(standardIndex))
                    throw Invalid($"clip '{name}' repeats a standard animation association");
            }
            else if (standardNames.Contains(name))
                throw Invalid($"matrix-only clip '{name}' collides with a standard animation");
        }

        foreach (var alias in aliasClips.EnumerateArray())
        {
            token.ThrowIfCancellationRequested();
            Fields(alias, ["name", "duration", "animation", "tracks"], token);
            var name = Text(alias, "name");
            if (!byName.Remove(name, out var clip))
                throw Invalid($"clip '{name}' is missing from the canonical declaration or is repeated");
            // Compare the JSON numbers before conversion: distinct intervals can round to the same single-precision value.
            if (!alias.TryGetProperty("duration", out var aliasDuration) ||
                !JsonElement.DeepEquals(aliasDuration, clip.GetProperty("duration")) ||
                OptionalAnimation(alias) != OptionalAnimation(clip))
                throw Invalid($"clip '{name}' contradicts the canonical duration or standard animation association");
            ValidateTracks(imported, clip, alias, name, token);
        }
        token.ThrowIfCancellationRequested();
    }

    /// <summary>Matches each alias by exact node and accessor identities without conflating duplicate display names.</summary>
    private static void ValidateTracks(SceneDocument imported, JsonElement canonical, JsonElement alias,
        string name, CancellationToken token)
    {
        var tracks = Array(canonical, "tracks");
        var aliases = Array(alias, "tracks");
        var restored = imported.Animations[Integer(canonical, "clip")];
        if (tracks.GetArrayLength() == 0 || tracks.GetArrayLength() != aliases.GetArrayLength() ||
            tracks.GetArrayLength() != restored.MatrixTracks.Count)
            throw Invalid($"clip '{name}' has missing or extra matrix tracks");
        var byNode = new Dictionary<int, JsonElement>();
        foreach (var track in tracks.EnumerateArray())
        {
            token.ThrowIfCancellationRequested();
            Fields(track, ["node", "input", "output", "interpolation", "curveDuration"], token);
            var node = Integer(track, "node");
            if ((uint)node >= (uint)imported.Nodes.Count || !byNode.TryAdd(node, track))
                throw Invalid($"clip '{name}' has an invalid or repeated canonical node");
        }
        foreach (var track in aliases.EnumerateArray())
        {
            token.ThrowIfCancellationRequested();
            Fields(track, ["node", "input", "output", "interpolation", "curveDuration"], token);
            var node = Integer(track, "node");
            if (!byNode.Remove(node, out var original))
                throw Invalid($"clip '{name}' has a missing or repeated node alias");
            var interpolation = Text(original, "interpolation") switch
            {
                "STEP_NEXT" => "STEP_NEXT",
                "LINEAR_EXTRAPOLATED_END" => "LINEAR",
                "GRANNY2_QUADRATIC" => "GRANNY2_QUADRATIC",
                _ => throw new NotSupportedException("The canonical matrix interpolation has no legacy AWE alias.")
            };
            if (Integer(track, "input") != Integer(original, "input") ||
                Integer(track, "output") != Integer(original, "output") || Text(track, "interpolation") != interpolation)
                throw Invalid($"clip '{name}' has conflicting matrix accessors or interpolation for node {node}");
            var hasAliasDuration = track.TryGetProperty("curveDuration", out var aliasDuration);
            var hasCanonicalDuration = original.TryGetProperty("curveDuration", out var canonicalDuration);
            if (interpolation == "GRANNY2_QUADRATIC")
            {
                if (!hasAliasDuration || !hasCanonicalDuration || !JsonElement.DeepEquals(aliasDuration, canonicalDuration))
                    throw Invalid($"clip '{name}' has conflicting quadratic curve duration for node {node}");
            }
            else if (hasAliasDuration || hasCanonicalDuration)
                throw Invalid($"clip '{name}' supplies a quadratic curve duration for another interpolation at node {node}");
        }
    }

    /// <summary>Rejects duplicate or unsupported semantic fields without accepting the last declaration silently.</summary>
    private static void Fields(JsonElement value, ReadOnlySpan<string> allowed, CancellationToken token)
    {
        if (value.ValueKind != JsonValueKind.Object) throw Invalid("protocol records must be objects");
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in value.EnumerateObject().Select(static property => property.Name))
        {
            token.ThrowIfCancellationRequested();
            if (!names.Add(name)) throw Invalid($"field '{name}' is repeated");
            if (!allowed.Contains(name))
                throw new NotSupportedException($"Matrix alias field '{name}' is not represented.");
        }
    }

    /// <summary>Reads a borrowed collection within the legacy protocol's fixed entry limit.</summary>
    private static JsonElement Array(JsonElement owner, string name)
    {
        if (!owner.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array || value.GetArrayLength() > 65536)
            throw Invalid($"'{name}' must be an array within the 65,536-entry limit");
        return value;
    }

    /// <summary>Reads an exact required text value without localization or normalization.</summary>
    private static string Text(JsonElement owner, string name)
    {
        if (!owner.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
            throw Invalid($"'{name}' must be a string");
        return value.GetString()!;
    }

    /// <summary>Reads a nonnegative integer reference or version without coercion.</summary>
    private static int Integer(JsonElement owner, string name)
    {
        if (!owner.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number ||
            !value.TryGetInt32(out var result) || result < 0) throw Invalid($"'{name}' must be a nonnegative integer");
        return result;
    }

    /// <summary>Distinguishes a matrix-only clip from its explicit standard animation association.</summary>
    private static int? OptionalAnimation(JsonElement owner) =>
        owner.TryGetProperty("animation", out _) ? Integer(owner, "animation") : null;

    /// <summary>Reads a finite authored interval without changing its exact protocol value.</summary>
    private static float Duration(JsonElement owner)
    {
        if (!owner.TryGetProperty("duration", out var value) || value.ValueKind != JsonValueKind.Number ||
            !value.TryGetSingle(out var result) || !float.IsFinite(result) || result < 0)
            throw Invalid("clip duration must be finite and nonnegative");
        return result;
    }

    /// <summary>Creates a consistent diagnostic identifying conflicting matrix metadata.</summary>
    private static InvalidDataException Invalid(string detail) => new($"Invalid AWE matrix aliases: {detail}.");
}
