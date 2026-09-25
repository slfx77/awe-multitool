// SPDX-License-Identifier: 0BSD
using System.Text.Json.Nodes;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Retains AWE's simultaneous clip selections beside the Shared writer's existing animation channels.</summary>
/// <remarks>This source-specific policy neither bakes a clock nor guarantees autoplay or independent loops
/// in ordinary glTF viewers. Compatible consumers must interpret the explicit intervals and weights.</remarks>
internal static class AweGltfTimelineMetadata
{
    /// <summary>Adds a bounded ordered timeline without changing source clips or overwriting existing root metadata.</summary>
    /// <param name="model">The exclusively owned graph built from the timeline's exact document.</param>
    /// <param name="timeline">The existing immutable source policy; the caller verifies its document reference.</param>
    /// <param name="cancellationToken">Cancels source-index mapping and metadata preparation before publication.</param>
    /// <exception cref="ArgumentNullException">The graph or timeline is null.</exception>
    /// <exception cref="InvalidDataException">The graph's animation count disagrees with source-order mapping,
    /// root metadata is not object-shaped, or the reserved timeline key already exists.</exception>
    /// <exception cref="OperationCanceledException">Preparation was canceled; the original graph metadata is unchanged.</exception>
    /// <remarks>Standard animation indices follow source order only for clips with transform or morph channels.
    /// Matrix-only clips have no standard index; their canonical matrix sidecar already uses source clip indices.
    /// Selected metadata is bounded by SceneAnimationTimeline.MaximumClips. Mapping costs O(a + c) time and O(c)
    /// auxiliary storage for a source animations and c selected clips, excluding the preserved extras copy.</remarks>
    internal static void Apply(ModelRoot model, SceneAnimationTimeline timeline, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(timeline);
        cancellationToken.ThrowIfCancellationRequested();
        var mapped = new Dictionary<int, int?>(timeline.Clips.Count);
        foreach (var clip in timeline.Clips)
        {
            cancellationToken.ThrowIfCancellationRequested();
            mapped.Add(clip.ClipIndex, null);
        }
        var standardCount = 0;
        for (var sourceIndex = 0; sourceIndex < timeline.Document.Animations.Count; sourceIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var source = timeline.Document.Animations[sourceIndex];
            if (source.TransformTracks.Count == 0 && source.MorphTracks.Count == 0) continue;
            if (mapped.ContainsKey(sourceIndex)) mapped[sourceIndex] = standardCount;
            standardCount++;
        }
        if (model.LogicalAnimations.Count != standardCount)
            throw new InvalidDataException("AWE timeline metadata requires the Shared graph's exact source-order animation mapping.");
        if (model.Extras is not null and not JsonObject)
            throw new InvalidDataException("AWE timeline metadata requires object-shaped root extras.");
        var extras = model.Extras?.DeepClone().AsObject() ?? new JsonObject();
        const string key = "aweAnimationTimeline";
        if (extras.ContainsKey(key))
            throw new InvalidDataException("Source extras already contain the reserved AWE animation timeline key.");
        var clips = new JsonArray();
        foreach (var clip in timeline.Clips)
        {
            cancellationToken.ThrowIfCancellationRequested();
            clips.Add(new JsonObject
            {
                ["sourceClipIndex"] = clip.ClipIndex,
                ["animationIndex"] = mapped[clip.ClipIndex],
                ["intervalEndSeconds"] = clip.IntervalEndSeconds,
                ["loop"] = clip.Loop,
                ["weight"] = clip.Weight
            });
        }
        extras.Add(key, new JsonObject { ["version"] = 1, ["clips"] = clips });
        cancellationToken.ThrowIfCancellationRequested();
        model.Extras = extras;
    }
}
