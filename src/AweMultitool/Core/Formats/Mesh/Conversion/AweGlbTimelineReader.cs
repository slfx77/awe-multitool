// SPDX-License-Identifier: 0BSD
using System.Text.Json;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Media.Models.Import;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Restores an explicit Shared or legacy AWE presentation timeline without guessing identities from clip names.</summary>
/// <remarks>The Shared reader restores certified output animation identities from its exact imported
/// glTF/extras envelope and rejects competing legacy declarations. The legacy AWE policy retains its
/// original source-index mapping in direct prepared-scene extras or that import envelope. No recursive
/// metadata search is performed. Canonical Shared sidecars restore legacy source clip order; legacy-only
/// matrix or synthesized flipbook clips cannot establish that source-index correspondence.</remarks>
internal static class AweGlbTimelineReader
{
    private const string Key = "aweAnimationTimeline";
    private static readonly int MaximumMetadataCharacters = 6 * new SceneGlbImportLimits().MaximumJsonBytes + "{\"glTF\":}".Length;
    private static readonly string[] TimelineFields = ["version", "clips"];
    private static readonly string[] ClipFields = ["sourceClipIndex", "animationIndex", "intervalEndSeconds", "loop", "weight"];
    private static readonly string[] CanonicalSidecars = ["multitoolMatrixAnimations", "multitoolPresentationAnimations", "multitoolTransformBases"];

    /// <summary>Reads bounded ordered selections over the exact imported or prepared scene.</summary>
    /// <param name="scene">The owned scene with imported clips and retained original root metadata.</param>
    /// <param name="cancellationToken">Cancels metadata parsing, selected rows and clip-index verification.</param>
    /// <returns>The declared timeline, including an explicitly empty selection, or null when no policy exists.</returns>
    /// <exception cref="ArgumentNullException">The scene is null.</exception>
    /// <exception cref="InvalidDataException">A declaration is malformed, duplicated, ambiguous or contradicts clip identities.</exception>
    /// <exception cref="NotSupportedException">The revision is unknown or retained metadata exceeds the bounded Shared JSON expansion allowance.</exception>
    /// <exception cref="OperationCanceledException">Reading is canceled; no partial policy is returned.</exception>
    /// <remarks>Selected storage is bounded by SceneAnimationTimeline.MaximumClips. Shared declarations use
    /// the Shared reader's output mapping. Legacy verification scans source clips and canonical sidecars
    /// without allocating a mapping proportional to all source animations.</remarks>
    internal static SceneAnimationTimeline? Read(ModelDocument scene, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scene);
        cancellationToken.ThrowIfCancellationRequested();
        if (scene.ExtrasJson is not { } text) return null;
        // One admitted source character may become a six-character JSON escape when metadata is retained.
        if (text.Length > MaximumMetadataCharacters)
            throw new NotSupportedException("AWE timeline metadata exceeds the bounded Shared GLB JSON expansion allowance.");
        cancellationToken.ThrowIfCancellationRequested();
        var shared = SceneGlbTimelineReader.Read(scene, cancellationToken);
        if (shared is not null) return shared;
        try
        {
            using var parsed = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 65 });
            cancellationToken.ThrowIfCancellationRequested();
            var root = parsed.RootElement;
            var direct = TryUnique(root, Key, out var policy, cancellationToken);
            var imported = false;
            var gltf = default(JsonElement);
            var extras = root;
            if (TryUnique(root, "glTF", out gltf, cancellationToken) && gltf.ValueKind == JsonValueKind.Object &&
                TryUnique(gltf, "extras", out var nested, cancellationToken) && nested.ValueKind == JsonValueKind.Object &&
                TryUnique(nested, Key, out var wrapped, cancellationToken))
            {
                if (direct) throw Invalid("both direct and imported root metadata declare a timeline");
                policy = wrapped;
                extras = nested;
                imported = true;
            }
            if (!direct && !imported) return null;
            if (Integer(Required(policy, "version", cancellationToken)) != 1)
                throw new NotSupportedException("Only aweAnimationTimeline version 1 is supported.");
            RequireFields(policy, TimelineFields, cancellationToken);
            if (TryUnique(extras, "aweMatrixAnimations", out _, cancellationToken) &&
                !TryUnique(extras, "multitoolMatrixAnimations", out _, cancellationToken))
                throw Invalid("legacy-only matrix metadata does not retain original source clip ordering");
            var rows = Required(policy, "clips", cancellationToken);
            if (rows.ValueKind != JsonValueKind.Array) throw Invalid("clips must be an array");
            if (rows.GetArrayLength() > SceneAnimationTimeline.MaximumClips)
                throw Invalid("the selected clip count exceeds the shared timeline limit");
            var clips = new List<SceneAnimationTimelineClip>(rows.GetArrayLength());
            var mappings = new Dictionary<int, int?>(rows.GetArrayLength());
            foreach (var row in rows.EnumerateArray())
            {
                cancellationToken.ThrowIfCancellationRequested();
                RequireFields(row, ClipFields, cancellationToken);
                var sourceIndex = Integer(row.GetProperty("sourceClipIndex"));
                var animation = row.GetProperty("animationIndex");
                int? animationIndex = animation.ValueKind == JsonValueKind.Null ? null : Integer(animation);
                if ((uint)sourceIndex >= (uint)scene.Animations.Count || !mappings.TryAdd(sourceIndex, animationIndex))
                    throw Invalid("source clip indices must be distinct and inside the scene");
                var interval = row.GetProperty("intervalEndSeconds");
                float? end = interval.ValueKind == JsonValueKind.Null ? null : Finite(interval);
                var loop = row.GetProperty("loop");
                if (loop.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw Invalid("loop must be Boolean");
                clips.Add(new SceneAnimationTimelineClip(sourceIndex, end, loop.GetBoolean(), Finite(row.GetProperty("weight"))));
            }
            var standardCount = 0;
            var nonstandard = new HashSet<int>();
            for (var sourceIndex = 0; sourceIndex < scene.Animations.Count; sourceIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var clip = scene.Animations[sourceIndex];
                var standard = clip.TransformTracks.Count > 0 || clip.MorphTracks.Count > 0;
                if (mappings.TryGetValue(sourceIndex, out var declared))
                {
                    int? expected = standard ? standardCount : null;
                    if (declared != expected) throw Invalid("animationIndex contradicts canonical source-order clip mapping");
                    if (!standard) nonstandard.Add(sourceIndex);
                }
                if (standard) standardCount++;
            }
            if (imported) RequireCanonicalMapping(gltf, extras, standardCount, nonstandard, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return new SceneAnimationTimeline(scene, clips, cancellationToken);
        }
        catch (JsonException exception) { throw Invalid("the retained JSON is malformed or exceeds depth 65 including its import envelope", exception); }
        catch (ArgumentException exception) { throw Invalid("a timeline interval, weight or clip domain is invalid", exception); }
    }

    /// <summary>Requires imported indices to refer to standard animations or explicit canonical nonstandard source slots.</summary>
    /// <param name="gltf">The complete original root retained by the Shared importer.</param>
    /// <param name="extras">Its original root extras containing the declared timeline.</param>
    /// <param name="standardCount">The actual source-order count of transform/morph-bearing clips.</param>
    /// <param name="nonstandard">Bounded selected slots still requiring canonical sidecar evidence.</param>
    /// <param name="token">Cancels sidecar traversal without publishing a partially checked policy.</param>
    private static void RequireCanonicalMapping(JsonElement gltf, JsonElement extras, int standardCount,
        HashSet<int> nonstandard, CancellationToken token)
    {
        var count = 0;
        if (TryUnique(gltf, "animations", out var standard, token))
        {
            if (standard.ValueKind != JsonValueKind.Array) throw Invalid("the original glTF animations field is not an array");
            count = standard.GetArrayLength();
        }
        if (count != standardCount) throw Invalid("the imported standard animation count changed");
        foreach (var name in CanonicalSidecars)
        {
            token.ThrowIfCancellationRequested();
            if (!TryUnique(extras, name, out var sidecar, token)) continue;
            var rows = Required(sidecar, "clips", token);
            if (rows.ValueKind != JsonValueKind.Array) throw Invalid("canonical sidecar clips must be an array");
            foreach (var row in rows.EnumerateArray())
            {
                token.ThrowIfCancellationRequested();
                var index = Integer(Required(row, "clip", token));
                if (!TryUnique(row, "animation", out _, token)) nonstandard.Remove(index);
            }
        }
        if (nonstandard.Count != 0) throw Invalid("a selected nonstandard clip has no canonical source-index declaration");
    }

    /// <summary>Checks the complete known record schema before GetProperty can choose a duplicate or hide a future field.</summary>
    /// <param name="value">The protocol record to inspect.</param><param name="names">All required exact field names.</param>
    /// <param name="token">Cancels each bounded field traversal.</param>
    private static void RequireFields(JsonElement value, string[] names, CancellationToken token)
    {
        if (value.ValueKind != JsonValueKind.Object) throw Invalid("a protocol record must be an object");
        var fields = 0;
        foreach (var property in value.EnumerateObject())
        {
            token.ThrowIfCancellationRequested();
            var index = Array.IndexOf(names, property.Name);
            if (index < 0 || (fields & (1 << index)) != 0) throw Invalid("a protocol field is unknown or duplicated");
            fields |= 1 << index;
        }
        if (fields != (1 << names.Length) - 1) throw Invalid("a required protocol field is absent");
    }

    /// <summary>Reads one exact field without accepting duplicate known declarations among unrelated metadata.</summary>
    /// <param name="owner">The object containing the optional field.</param><param name="name">The exact field name.</param>
    /// <param name="value">Receives its borrowed JSON value.</param><param name="token">Cancels metadata traversal.</param>
    /// <returns>Whether the field exists once.</returns>
    private static bool TryUnique(JsonElement owner, string name, out JsonElement value, CancellationToken token)
    {
        if (owner.ValueKind != JsonValueKind.Object) throw Invalid("a metadata container must be an object");
        value = default;
        var found = false;
        foreach (var property in owner.EnumerateObject())
        {
            token.ThrowIfCancellationRequested();
            if (!property.NameEquals(name)) continue;
            if (found) throw Invalid("a known metadata field is duplicated");
            found = true;
            value = property.Value;
        }
        return found;
    }

    /// <summary>Reads a required field after rejecting an absent or duplicate declaration.</summary>
    /// <param name="owner">The protocol object.</param><param name="name">The required exact name.</param>
    /// <param name="token">Cancels field traversal.</param><returns>The borrowed JSON field.</returns>
    private static JsonElement Required(JsonElement owner, string name, CancellationToken token) =>
        TryUnique(owner, name, out var value, token) ? value : throw Invalid("a required protocol field is absent");

    /// <summary>Reads a signed integer without converting strings, fractions or out-of-range values.</summary>
    /// <param name="value">The declared JSON number.</param><returns>The exact represented integer.</returns>
    private static int Integer(JsonElement value) => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var result)
        ? result : throw Invalid("an index or revision must be a signed 32-bit integer");

    /// <summary>Reads a finite Float32 interval or weight; the shared descriptor validates its domain.</summary>
    /// <param name="value">The declared JSON number.</param><returns>The finite component.</returns>
    private static float Finite(JsonElement value) => value.ValueKind == JsonValueKind.Number && value.TryGetSingle(out var result) && float.IsFinite(result)
        ? result : throw Invalid("an interval or weight must be a finite Float32 number");

    /// <summary>Reports malformed source policy without silently selecting a default playback policy.</summary>
    /// <param name="reason">The failed protocol condition.</param><param name="inner">The original parser or domain error.</param>
    /// <returns>An explicit data failure suitable for preparation and capture callers.</returns>
    private static InvalidDataException Invalid(string reason, Exception? inner = null) => new("Invalid AWE animation timeline: " + reason + ".", inner);
}
