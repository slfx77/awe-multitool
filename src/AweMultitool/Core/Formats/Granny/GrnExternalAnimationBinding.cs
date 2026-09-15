using AweMultitool.Core.BinaryIO;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Matches an external Granny 1 clip through validated authored bone names and parent relationships.</summary>
/// <remarks>File-local object references never cross file boundaries. This adapter resolves identities only;
/// it does not rebase transforms, infer bind poses, or mutate either skeleton or clip.</remarks>
internal static class GrnExternalAnimationBinding
{
    /// <summary>Resolves target bones to exact source clip tracks after validating both complete reference hierarchies.</summary>
    /// <param name="model">The target model whose 0506 order defines the result slots.</param>
    /// <param name="animation">The separate source file owning the clip's object references.</param>
    /// <param name="clip">The source file's decoded clip, with one explicit object reference per source bone.</param>
    /// <returns>A new target-bone-to-source-track map; minus one preserves an unmatched target bone's model rest transform.</returns>
    /// <exception cref="ArgumentNullException">A required source is null.</exception>
    /// <exception cref="InvalidDataException">Explicit identities are absent or malformed, names are ambiguous,
    /// parent forests are invalid, matched parent relationships differ, or no authored bone name overlaps.</exception>
    /// <remarks>Validation completes before returning a map. Source-only helper bones remain validated but do not
    /// produce target tracks. Parent traversal and matching take O(target bones + source bones + source tracks)
    /// time and storage after the existing source-record identity reader completes.</remarks>
    internal static int[] Resolve(GrannyFile model, GrannyFile animation, GrnClip clip)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(animation);
        ArgumentNullException.ThrowIfNull(clip);
        var modelBody = model.Body ?? throw new InvalidDataException("The target Granny 1 model has no body section.");
        var sourceBody = animation.Body ?? throw new InvalidDataException("The source Granny 1 animation has no body section.");
        var modelBones = modelBody.OfCode(0x0506).ToArray();
        var sourceBones = sourceBody.OfCode(0x0506).ToArray();
        var modelIdentity = GrnSkeletonIdentityMap.Read(modelBody, modelBones.Length) ??
            throw new InvalidDataException("The target Granny 1 model has no explicit skeleton identity table.");
        var sourceIdentity = GrnSkeletonIdentityMap.Read(sourceBody, sourceBones.Length) ??
            throw new InvalidDataException("The source Granny 1 animation has no explicit skeleton identity table.");
        var modelParents = ReadParents(modelBones);
        var sourceParents = ReadParents(sourceBones);
        _ = IndexNames(modelIdentity.BoneNames);
        var sourceByName = IndexNames(sourceIdentity.BoneNames);
        var sourceTracks = sourceIdentity.MatchTracks(clip);
        var result = new int[modelBones.Length];
        Array.Fill(result, -1);
        var matched = 0;
        for (var target = 0; target < result.Length; target++)
        {
            var name = modelIdentity.BoneNames[target];
            if (!sourceByName.TryGetValue(name, out var source)) continue;
            var targetParent = modelParents[target];
            var sourceParent = sourceParents[source];
            if ((targetParent < 0) != (sourceParent < 0) ||
                targetParent >= 0 && !StringComparer.Ordinal.Equals(
                    modelIdentity.BoneNames[targetParent], sourceIdentity.BoneNames[sourceParent]))
                throw new InvalidDataException($"Granny 1 bone '{name}' has different authored parent relationships across files.");
            result[target] = sourceTracks[source];
            matched++;
        }
        if (matched == 0)
            throw new InvalidDataException("The Granny 1 model and animation share no authored bone names.");
        return result;
    }

    /// <summary>Builds a case-sensitive unique-name index without choosing an arbitrary duplicate.</summary>
    /// <param name="names">The validated source names in bone order.</param>
    /// <returns>Each exact authored name mapped to its sole source bone index.</returns>
    /// <exception cref="InvalidDataException">An authored name occurs more than once.</exception>
    private static Dictionary<string, int> IndexNames(IReadOnlyList<string> names)
    {
        var indices = new Dictionary<string, int>(names.Count, StringComparer.Ordinal);
        for (var bone = 0; bone < names.Count; bone++)
            if (!indices.TryAdd(names[bone], bone))
                throw new InvalidDataException($"The Granny 1 skeleton repeats authored bone name '{names[bone]}'.");
        return indices;
    }

    /// <summary>Reads zero-based parent words, converts authored self-parent roots, and validates every chain iteratively.</summary>
    /// <param name="bones">The source file's complete 0506 array in authored order.</param>
    /// <returns>A new parent array containing minus one only for authored roots.</returns>
    /// <exception cref="InvalidDataException">A parent word is truncated, outside its source array, or participates in a cycle.</exception>
    private static int[] ReadParents(IReadOnlyList<GrannyRecord> bones)
    {
        var parents = new int[bones.Count];
        for (var bone = 0; bone < bones.Count; bone++)
        {
            if (bones[bone].Payload.Length < sizeof(uint))
                throw new InvalidDataException("A Granny 1 bone has a truncated parent reference.");
            var parent = LittleEndian.U32(bones[bone].Payload.Span, 0);
            if (parent >= bones.Count)
                throw new InvalidDataException("A Granny 1 bone parent reference is outside its source skeleton.");
            parents[bone] = parent == bone ? -1 : (int)parent;
        }

        var state = new byte[parents.Length];
        for (var start = 0; start < parents.Length; start++)
        {
            if (state[start] != 0) continue;
            var current = start;
            while (current >= 0 && state[current] == 0)
            {
                state[current] = 1;
                current = parents[current];
            }
            if (current >= 0 && state[current] == 1)
                throw new InvalidDataException("The Granny 1 skeleton parent references contain a cycle.");
            current = start;
            while (current >= 0 && state[current] == 1)
            {
                state[current] = 2;
                current = parents[current];
            }
        }
        return parents;
    }
}
