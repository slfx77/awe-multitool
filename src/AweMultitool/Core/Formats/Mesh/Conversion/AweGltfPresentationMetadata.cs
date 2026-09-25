using System.Globalization;
using System.Text.Json.Nodes;
using SharpGLTF.Schema2;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Adds AWE's retained browser tags to the shared writer's exact-index graph without writing geometry or animation.</summary>
/// <remarks>The canonical shared presentation metadata remains intact. These aliases keep existing capture and
/// browser consumers working until their native replacements pass parity.</remarks>
internal static class AweGltfPresentationMetadata
{
    /// <summary>Maps source sky, billboard, flipbook and additive tags onto their corresponding shared graph objects.</summary>
    /// <param name="graph">The exclusively owned shared graph, with source-ordered node and material identities.</param>
    /// <param name="source">The unchanged game model from which the shared scene was prepared.</param>
    /// <param name="retainAdditive">Whether preview materials retain native additive blending rather than a baked disk fallback.</param>
    /// <param name="cancellationToken">Cancellation observed for each source node and material.</param>
    /// <param name="legacyRigidExport">Whether unknown billboard values retain the rigid writer's spherical
    /// alias. Raw flipbook tags are retained independently of typed native playback admission.</param>
    /// <exception cref="InvalidDataException">Source identities do not match the graph, an effect is unknown, or a reserved tag collides.</exception>
    internal static void Apply(ModelRoot graph, LegacyModelDocument source, bool retainAdditive,
        CancellationToken cancellationToken, bool legacyRigidExport = false)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        if (graph.LogicalNodes.Count != source.Nodes.Count || graph.LogicalMaterials.Count < source.Materials.Count)
            throw new InvalidDataException("AWE compatibility tags require the shared graph's original source indices.");
        for (var index = 0; index < source.Nodes.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sourceNode = source.Nodes[index];
            if (!sourceNode.Sky && sourceNode.Billboard is null && sourceNode.Flipbook is null) continue;
            var node = graph.LogicalNodes[index];
            var extras = node.Extras?.AsObject() ?? new JsonObject();
            if (sourceNode.Sky) Add(extras, "sky", JsonValue.Create(true));
            if (sourceNode.Billboard is { } billboard)
            {
                var mode = billboard switch
                {
                    ModelBillboard.Axial => "axial",
                    ModelBillboard.Spherical => "spherical",
                    _ when legacyRigidExport => "spherical",
                    _ => throw new InvalidDataException("An unknown AWE billboard cannot be exported to the retained browser.")
                };
                Add(extras, "billboard", JsonValue.Create(mode));
            }
            if (sourceNode.Flipbook is { } frame)
            {
                var tag = string.Create(CultureInfo.InvariantCulture,
                    $"{frame.Group}:{frame.Frame}:{frame.Count}:{frame.PeriodMs:R}");
                Add(extras, "flipbook", JsonValue.Create(tag));
            }
            node.Extras = extras;
        }
        if (!retainAdditive) return;
        for (var index = 0; index < source.Materials.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (source.Materials[index].AlphaMode != ModelAlphaMode.Add) continue;
            var material = graph.LogicalMaterials[index];
            var extras = material.Extras?.AsObject() ?? new JsonObject();
            Add(extras, "blend", JsonValue.Create("add"));
            material.Extras = extras;
        }
    }

    /// <summary>Appends one application-owned alias without replacing source or canonical shared metadata.</summary>
    /// <param name="extras">The mutable output-only metadata object.</param>
    /// <param name="key">The compatibility key consumed by AWE's retained browser.</param>
    /// <param name="value">The freshly created value to transfer to the graph.</param>
    /// <exception cref="InvalidDataException">The graph already contains the reserved application key.</exception>
    private static void Add(JsonObject extras, string key, JsonNode value)
    {
        if (extras.ContainsKey(key)) throw new InvalidDataException($"Source metadata already contains AWE compatibility key '{key}'.");
        extras.Add(key, value);
    }
}
