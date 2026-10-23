using System.Globalization;
using System.Text.Json.Nodes;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Preserves the legacy writer's name-based morph clock and missing-pose timing during export.</summary>
/// <remarks>Already admitted clocks retain their indexed mesh identities unless the caller explicitly migrates
/// another path that previously selected the legacy writer. Native and source timing admission remain unchanged.</remarks>
internal static class AweExportMorphTiming
{
    private const string MetadataName = "aweMorphTimingFallback";

    /// <summary>Prepares exact pose clocks for a document that previously required the legacy morph writer.</summary>
    /// <param name="source">The retained export geometry whose clocks and source buffers are never modified.</param>
    /// <param name="token">Cancellation checked during mesh, primitive, clock and collection traversal.</param>
    /// <param name="clockSource">The original document supplying name-based and document clocks before geometry
    /// recovery removes their providers; null uses the retained source itself.</param>
    /// <param name="forceLegacyClockLookup">Whether another explicitly migrated compatibility path previously
    /// selected the legacy name-based clock even when every retained morph clock is locally valid.</param>
    /// <returns>The source without retained morph targets or without a required compatibility policy;
    /// otherwise an export snapshot sharing unchanged content.</returns>
    /// <exception cref="ArgumentNullException">The source document is null.</exception>
    /// <exception cref="InvalidDataException">Metadata collides or an effective key is negative or nonfinite.</exception>
    /// <remarks>Once fallback is required, every morph mesh chooses the first nonempty mesh clock with the same
    /// ordinal name, then the document clock, then pose/30 seconds for missing entries. Extra entries survive
    /// only in provenance, with ignored nonfinite values retaining their exact Float32 bits. Descending and
    /// coincident nonnegative times remain in pose order for later key sorting.
    /// Primitive and target identities, repeated mesh aliases and complete source fields survive unchanged.
    /// Work and storage are linear in document collections, original clock entries and emitted pose entries;
    /// selected name-clock providers are recorded once, without copying geometry or morph buffers. Metadata mesh
    /// rows identify the retained geometry's prepared mesh indices; clock providers retain original source indices.</remarks>
    internal static LegacyModelDocument Prepare(LegacyModelDocument source, CancellationToken token,
        LegacyModelDocument? clockSource = null, bool forceLegacyClockLookup = false)
    {
        ArgumentNullException.ThrowIfNull(source);
        token.ThrowIfCancellationRequested();
        if (forceLegacyClockLookup ? !HasMorphTargets(source, token) : !RequiresPreparation(source, token)) return source;
        clockSource ??= source;

        var extras = SourceExtras(source);
        var documentClock = ClockJson(clockSource.Animation?.FrameTimes, token);
        var nameClocks = NameClocks(clockSource, token);
        var result = Snapshot(source, token);
        var replacements = new Dictionary<ModelMesh, ModelMesh>(ReferenceEqualityComparer.Instance);
        var recordedClocks = new HashSet<int>();
        var clocks = new JsonArray();
        var meshes = new JsonArray();
        for (var meshIndex = 0; meshIndex < source.Meshes.Count; meshIndex++)
        {
            token.ThrowIfCancellationRequested();
            var mesh = source.Meshes[meshIndex];
            var targets = TargetCount(mesh, token);
            if (targets == 0)
            {
                result.Meshes.Add(mesh);
                continue;
            }

            var originalClock = ClockJson(mesh.FrameTimes, token);
            var clock = clockSource.Animation?.FrameTimes;
            var origin = clock is null ? "30fps" : "document";
            int? clockMesh = null;
            if (nameClocks.TryGetValue(mesh.Name, out var selected))
            {
                clock = selected.Times;
                clockMesh = selected.MeshIndex;
                origin = "mesh-name";
                if (recordedClocks.Add(selected.MeshIndex))
                    clocks.Add(new JsonObject
                    {
                        ["sourceMesh"] = selected.MeshIndex,
                        ["name"] = mesh.Name,
                        ["frameTimes"] = ClockJson(selected.Times, token)
                    });
            }
            var times = PoseTimes(mesh.Name, targets, clock, token);
            var effective = mesh.FrameTimes ?? source.Animation?.FrameTimes;
            if (SameClock(effective, times, token)) result.Meshes.Add(mesh);
            else
            {
                if (!replacements.TryGetValue(mesh, out var replacement))
                {
                    replacement = new ModelMesh { Name = mesh.Name, FrameTimes = times };
                    CopyCollection(mesh.Primitives, replacement.Primitives, token);
                    replacements.Add(mesh, replacement);
                }
                result.Meshes.Add(replacement);
            }
            meshes.Add(new JsonObject
            {
                ["preparedMesh"] = meshIndex,
                ["name"] = mesh.Name,
                ["sourceFrameTimes"] = originalClock,
                ["clockOrigin"] = origin,
                ["clockSourceMesh"] = clockMesh,
                ["fallbackStartPose"] = Math.Min(clock?.Count ?? 0, times.Length),
                ["poseTimes"] = ClockJson(times, token)
            });
        }

        extras.Add(MetadataName, new JsonObject
        {
            ["version"] = 1,
            ["policy"] = "legacy-name-clock-30fps",
            ["sourceDocumentFrameTimes"] = documentClock,
            ["sourceMeshClocks"] = clocks,
            ["meshes"] = meshes
        });
        token.ThrowIfCancellationRequested();
        result.ExtrasJson = SceneJson.Serialize(extras);
        token.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>Avoids creating timing provenance when a forced compatibility path has no retained morph geometry.</summary>
    /// <param name="source">The retained source meshes whose target buffers remain unchanged.</param>
    /// <param name="token">Cancellation checked for each mesh and primitive.</param>
    /// <returns>Whether at least one retained primitive carries a morph target.</returns>
    private static bool HasMorphTargets(LegacyModelDocument source, CancellationToken token)
    {
        foreach (var mesh in source.Meshes)
        {
            token.ThrowIfCancellationRequested();
            if (TargetCount(mesh, token) > 0) return true;
        }
        return false;
    }

    /// <summary>Detects the precise timing domain rejected by ordinary shared adaptation.</summary>
    /// <param name="source">The unchanged source with mesh-local or document fallback times.</param>
    /// <param name="token">Cancellation checked for each primitive and timestamp.</param>
    /// <returns>Whether any morph clock is missing, incorrectly sized, descending, negative or nonfinite.</returns>
    private static bool RequiresPreparation(LegacyModelDocument source, CancellationToken token)
    {
        foreach (var mesh in source.Meshes)
        {
            token.ThrowIfCancellationRequested();
            var targets = TargetCount(mesh, token);
            if (targets == 0) continue;
            var clock = mesh.FrameTimes ?? source.Animation?.FrameTimes;
            if (clock is null || clock.Count != checked(targets + 1)) return true;
            for (var index = 0; index < clock.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                if (!float.IsFinite(clock[index]) || clock[index] < 0 ||
                    index > 0 && clock[index] < clock[index - 1]) return true;
            }
        }
        return false;
    }

    /// <summary>Finds the complete ordinal target domain without inspecting or changing any target buffers.</summary>
    /// <param name="mesh">The unchanged mesh, including any empty or static primitive collection.</param>
    /// <param name="token">Cancellation checked for every primitive.</param>
    /// <returns>The maximum primitive target count, or zero for a static mesh.</returns>
    private static int TargetCount(ModelMesh mesh, CancellationToken token)
    {
        var targets = 0;
        foreach (var primitive in mesh.Primitives)
        {
            token.ThrowIfCancellationRequested();
            targets = Math.Max(targets, primitive.MorphTargets.Count);
        }
        return targets;
    }

    /// <summary>Indexes the first nonempty clock for each exact mesh name across all source meshes.</summary>
    /// <param name="source">The unchanged source mesh order, including static clock providers.</param>
    /// <param name="token">Cancellation checked for each mesh.</param>
    /// <returns>Borrowed clock providers with their original source mesh identities.</returns>
    private static Dictionary<string, (int MeshIndex, IReadOnlyList<float> Times)> NameClocks(
        LegacyModelDocument source, CancellationToken token)
    {
        var result = new Dictionary<string, (int MeshIndex, IReadOnlyList<float> Times)>(StringComparer.Ordinal);
        for (var index = 0; index < source.Meshes.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var mesh = source.Meshes[index];
            if (mesh.FrameTimes is { Count: > 0 } clock) result.TryAdd(mesh.Name, (index, clock));
        }
        return result;
    }

    /// <summary>Retains supplied pose timestamps and supplies the historical 30 Hz value only for missing entries.</summary>
    /// <param name="meshName">The mesh label used only in error context.</param>
    /// <param name="targets">The unchanged maximum primitive target count.</param>
    /// <param name="clock">The selected name-based or document clock, or null when every pose needs fallback.</param>
    /// <param name="token">Cancellation checked for every emitted pose timestamp.</param>
    /// <returns>One finite nonnegative timestamp per pose, retaining authored order and coincident keys.</returns>
    /// <exception cref="InvalidDataException">An effective pose timestamp is negative or nonfinite.</exception>
    private static float[] PoseTimes(string meshName, int targets, IReadOnlyList<float>? clock, CancellationToken token)
    {
        var result = new float[checked(targets + 1)];
        for (var pose = 0; pose < result.Length; pose++)
        {
            token.ThrowIfCancellationRequested();
            var time = clock is not null && pose < clock.Count ? clock[pose] : pose / 30f;
            if (!float.IsFinite(time) || time < 0)
                throw new InvalidDataException($"Mesh '{meshName}' has a negative or nonfinite effective morph time at pose {pose}.");
            result[pose] = time;
        }
        return result;
    }

    /// <summary>Compares exact timestamp bits without replacing an already identical source clock.</summary>
    /// <param name="source">The original effective clock, or null when no source clock exists.</param>
    /// <param name="prepared">The complete resulting pose times.</param>
    /// <param name="token">Cancellation checked for every compared timestamp.</param>
    /// <returns>Whether the mesh shell can remain unchanged.</returns>
    private static bool SameClock(IReadOnlyList<float>? source, float[] prepared, CancellationToken token)
    {
        if (source is null || source.Count != prepared.Length) return false;
        for (var index = 0; index < source.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            if (BitConverter.SingleToInt32Bits(source[index]) != BitConverter.SingleToInt32Bits(prepared[index])) return false;
        }
        return true;
    }

    /// <summary>Retains a complete original or resulting clock, including exact bits of ignored nonfinite values.</summary>
    /// <param name="clock">The complete clock, with null preserving the absence of authored timing.</param>
    /// <param name="token">Cancellation checked for every copied timestamp.</param>
    /// <returns>An owned array of finite numeric values or objects containing eight uppercase hexadecimal
    /// Float32 bits, or null when no clock exists.</returns>
    /// <remarks>Only provenance permits nonfinite values. Effective pose keys are separately validated before export.</remarks>
    private static JsonArray? ClockJson(IReadOnlyList<float>? clock, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (clock is null) return null;
        var result = new JsonArray();
        foreach (var time in clock)
        {
            token.ThrowIfCancellationRequested();
            if (float.IsFinite(time)) result.Add((JsonNode?)JsonValue.Create(time));
            else result.Add(new JsonObject
            {
                ["float32Bits"] = BitConverter.SingleToUInt32Bits(time).ToString("X8", CultureInfo.InvariantCulture)
            });
        }
        return result;
    }

    /// <summary>Copies every document field except separately prepared mesh shells and metadata.</summary>
    /// <param name="source">The unchanged document with complete source state.</param>
    /// <param name="token">Cancellation checked while copying collection references.</param>
    /// <returns>A snapshot borrowing geometry, source clocks, materials, skins, animation and diagnostics.</returns>
    private static LegacyModelDocument Snapshot(LegacyModelDocument source, CancellationToken token)
    {
        var result = new LegacyModelDocument
        {
            Name = source.Name,
            SourceKind = source.SourceKind,
            SourceIdentity = source.SourceIdentity,
            AnimationSourceIdentity = source.AnimationSourceIdentity,
            Animation = source.Animation,
            TriangleCount = source.TriangleCount,
            RequiresLegacyBindExport = source.RequiresLegacyBindExport
        };
        CopyCollection(source.Scenes, result.Scenes, token);
        CopyCollection(source.Nodes, result.Nodes, token);
        CopyCollection(source.Materials, result.Materials, token);
        CopyCollection(source.Textures, result.Textures, token);
        CopyCollection(source.Skins, result.Skins, token);
        CopyCollection(source.SkeletalAnimations, result.SkeletalAnimations, token);
        CopyCollection(source.Diagnostics, result.Diagnostics, token);
        CopyCollection(source.NativePreviewLimitations, result.NativePreviewLimitations, token);
        return result;
    }

    /// <summary>Preserves collection order and aliases with cancellation at bounded intervals.</summary>
    /// <typeparam name="T">An unchanged source collection element.</typeparam>
    /// <param name="source">The stable original collection.</param>
    /// <param name="destination">The owned snapshot collection.</param>
    /// <param name="token">Cancellation checked while copying references.</param>
    private static void CopyCollection<T>(IReadOnlyList<T> source, List<T> destination, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        for (var index = 0; index < source.Count; index++)
        {
            if ((index & 1023) == 0) token.ThrowIfCancellationRequested();
            destination.Add(source[index]);
        }
    }

    /// <summary>Preserves object-shaped source extras without replacing reserved timing provenance.</summary>
    /// <param name="source">The unchanged source metadata.</param>
    /// <returns>An owned metadata object retaining every source property.</returns>
    /// <exception cref="InvalidDataException">Source metadata is not an object or already declares this policy.</exception>
    private static JsonObject SourceExtras(LegacyModelDocument source)
    {
        var extras = source.ExtrasJson is { } json
            ? JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException("Model source metadata must be an object.")
            : new JsonObject();
        if (extras.ContainsKey(MetadataName))
            throw new InvalidDataException("Source metadata already declares AWE morph timing fallback.");
        return extras;
    }
}
