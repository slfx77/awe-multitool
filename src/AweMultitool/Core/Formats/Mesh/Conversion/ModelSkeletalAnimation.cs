using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>A skeletal animation clip — one set of per-bone tracks.</summary>
public sealed class ModelSkeletalAnimation
{
    public required string Name { get; init; }

    public List<ModelBoneTrack> Tracks { get; } = [];

    /// <summary>Constant affine placement corrections applied after sampling each targeted node's local TRS.</summary>
    public List<SceneTransformBasis> TransformBases { get; } = [];

    /// <summary>Historical root channels used only by browser and ordinary interchange export when they differ from native playback.</summary>
    internal List<ModelBoneTrack>? LegacyExportTracks { get; set; }

    /// <summary>The historical export failure, deferred so unsupported legacy projection cannot prevent exact native playback.</summary>
    internal string? LegacyExportError { get; set; }

    /// <summary>
    ///     Full local-matrix channels that cannot be represented by the TRS tracks above.
    /// </summary>
    /// <remarks>
    ///     Standard glTF animation has no matrix target. The GLB exporter therefore preserves these
    ///     renderer-neutral channels in versioned application extras backed by binary matrix accessors;
    ///     the bundled viewer consumes that sidecar without reducing shear to diagonal scale.
    /// </remarks>
    public List<ModelMatrixTrack> MatrixTracks { get; } = [];

    public float Duration { get; set; }
}
