using System.Text.Json.Nodes;
using SharpGLTF.Schema2;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Projects shared matrix animation metadata into the protocol consumed by AWE's retained viewer.</summary>
/// <remarks>Both declarations reference the same exact binary accessors. Geometry, keys, clip ordering and
/// canonical source metadata remain owned by the shared writer.</remarks>
internal static class AweGltfMatrixMetadata
{
    /// <summary>Adds compatible aliases without allocating animation buffers or matching display names.</summary>
    /// <param name="graph">The exclusively owned graph returned by the shared scene writer.</param>
    /// <param name="cancellationToken">Cancellation checked before mutation and for every clip and track.</param>
    /// <exception cref="InvalidDataException">The graph contains malformed canonical metadata or a conflicting reserved alias.</exception>
    /// <exception cref="NotSupportedException">The canonical revision or interpolation cannot be represented by the retained viewer.</exception>
    /// <remarks>Work and auxiliary storage are proportional to the clip and track counts, independent of key-buffer size.
    /// The graph is mutated only after the complete alias declaration has been prepared.</remarks>
    internal static void Apply(ModelRoot graph, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(graph);
        cancellationToken.ThrowIfCancellationRequested();
        if (graph.Extras is not JsonObject extras || !extras.TryGetPropertyValue("multitoolMatrixAnimations", out var value))
            return;
        if (extras.ContainsKey("aweMatrixAnimations"))
            throw new InvalidDataException("Source metadata already contains AWE compatibility key 'aweMatrixAnimations'.");
        if (value is not JsonObject metadata || metadata["clips"] is not JsonArray clips)
            throw new InvalidDataException("Shared matrix animation metadata must contain a clip array.");
        if (Required(metadata, "version").GetValue<int>() != 1)
            throw new NotSupportedException("Only shared matrix animation version 1 has an AWE viewer alias.");

        var aliases = new JsonArray();
        foreach (var item in clips)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (item is not JsonObject clip || clip["tracks"] is not JsonArray tracks)
                throw new InvalidDataException("Shared matrix animation clips must contain track arrays.");
            var alias = new JsonObject
            {
                ["clip"] = Required(clip, "clip").DeepClone(),
                ["name"] = Required(clip, "name").DeepClone(),
                ["duration"] = Required(clip, "duration").DeepClone()
            };
            // The retained browser ignores clip; native readers use it instead of ambiguous display names.
            // A source clip index is not a glTF animation index: preceding matrix-only clips occupy no standard slot.
            if (clip.TryGetPropertyValue("animation", out var animation))
                alias["animation"] = animation?.DeepClone() ?? throw new InvalidDataException("A standard animation reference cannot be null.");
            var aliasTracks = new JsonArray();
            foreach (var trackItem in tracks)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (trackItem is not JsonObject track)
                    throw new InvalidDataException("A shared matrix animation track must be an object.");
                var aliasTrack = new JsonObject
                {
                    ["node"] = Required(track, "node").DeepClone(),
                    ["input"] = Required(track, "input").DeepClone(),
                    ["output"] = Required(track, "output").DeepClone(),
                    ["interpolation"] = Required(track, "interpolation").GetValue<string>() switch
                    {
                        "STEP_NEXT" => "STEP_NEXT",
                        "LINEAR_EXTRAPOLATED_END" => "LINEAR",
                        "GRANNY2_QUADRATIC" => "GRANNY2_QUADRATIC",
                        _ => throw new NotSupportedException("The shared matrix interpolation has no exact AWE viewer equivalent.")
                    }
                };
                if (Required(track, "interpolation").GetValue<string>() == "GRANNY2_QUADRATIC")
                    aliasTrack["curveDuration"] = Required(track, "curveDuration").DeepClone();
                aliasTracks.Add(aliasTrack);
            }
            alias["tracks"] = aliasTracks;
            aliases.Add(alias);
        }
        cancellationToken.ThrowIfCancellationRequested();
        extras.Add("aweMatrixAnimations", new JsonObject { ["version"] = 1, ["clips"] = aliases });
    }

    /// <summary>Reads one scalar from the generated protocol without substituting a default for absent data.</summary>
    /// <param name="owner">The generated clip, track or protocol record.</param>
    /// <param name="name">The exact machine field name.</param>
    /// <returns>The borrowed scalar, which the caller clones before adding it to another JSON parent.</returns>
    /// <exception cref="InvalidDataException">The required field is absent, null or structured.</exception>
    private static JsonValue Required(JsonObject owner, string name) => owner[name] as JsonValue ??
        throw new InvalidDataException($"Shared matrix animation metadata requires scalar '{name}'.");
}
