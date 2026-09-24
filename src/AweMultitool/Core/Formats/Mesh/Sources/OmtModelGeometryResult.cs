// SPDX-License-Identifier: 0BSD
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Owns one source-coordinate OMT mesh and its independently retained source declarations.</summary>
public sealed class OmtModelGeometryResult
{
    /// <summary>Snapshots metadata and diagnostics without retaining mutable parser arrays.</summary>
    public OmtModelGeometryResult(SceneMesh? mesh, IEnumerable<SceneNativeState> nativeStates,
        IEnumerable<SceneDiagnostic> diagnostics)
    {
        Mesh = mesh;
        NativeStates = Array.AsReadOnly(nativeStates.ToArray());
        Diagnostics = Array.AsReadOnly(diagnostics.ToArray());
    }

    /// <summary>The owned mesh, or null for an empty source shape; primitive ordinal equals original polygon ordinal.</summary>
    public SceneMesh? Mesh { get; }
    /// <summary>Source declarations addressed to mesh zero and its original polygon primitives, or node zero when no mesh exists.</summary>
    /// <remarks>A caller combining meshes must remap these references without changing their nested identities.</remarks>
    public IReadOnlyList<SceneNativeState> NativeStates { get; }
    /// <summary>Explicit geometry interpretation and source-normal limitations.</summary>
    public IReadOnlyList<SceneDiagnostic> Diagnostics { get; }
}
