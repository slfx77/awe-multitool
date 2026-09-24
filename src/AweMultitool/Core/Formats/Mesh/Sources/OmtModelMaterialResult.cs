// SPDX-License-Identifier: 0BSD
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Returns a limited material projection together with its original state and explicit interpretation gaps.</summary>
public sealed class OmtModelMaterialResult
{
    /// <summary>Snapshots the parser-independent material, bounded native rows and projection diagnostics.</summary>
    /// <param name="material">The source-bearing Shared material and its derived portable summary.</param>
    /// <param name="nativeStates">Exact original fields and trailer segments targeting this material.</param>
    /// <param name="diagnostics">Limitations which prevent treating the projection as verified rendering.</param>
    internal OmtModelMaterialResult(SceneMaterial material, List<SceneNativeState> nativeStates,
        List<SceneDiagnostic> diagnostics)
    {
        Material = material;
        NativeStates = nativeStates.AsReadOnly();
        Diagnostics = diagnostics.AsReadOnly();
    }

    /// <summary>The derived Shared material retaining its exact finite source factors.</summary>
    public SceneMaterial Material { get; }

    /// <summary>Original material data, including exact channels, float bits, flags and complete trailers.</summary>
    public IReadOnlyList<SceneNativeState> NativeStates { get; }

    /// <summary>Explicit unverified or unrepresented rendering behavior; these are not successful parity evidence.</summary>
    public IReadOnlyList<SceneDiagnostic> Diagnostics { get; }
}
