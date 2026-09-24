// SPDX-License-Identifier: 0BSD
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>An owned source model and the exact parser-to-document identities used by source coverage.</summary>
public sealed class AseModelDocumentBuildResult
{
    /// <summary>Snapshots the conversion maps without retaining mutable parser objects.</summary>
    public AseModelDocumentBuildResult(ModelDocument document, IEnumerable<AseModelObjectMapping> objects,
        IEnumerable<AseModelMaterialMapping> materials)
    {
        Document = document;
        Objects = Array.AsReadOnly(objects.ToArray());
        Materials = Array.AsReadOnly(materials.ToArray());
    }

    /// <summary>The immutable source-coordinate document.</summary>
    public ModelDocument Document { get; }
    /// <summary>Object mappings in the original parser order, including objects without geometry.</summary>
    public IReadOnlyList<AseModelObjectMapping> Objects { get; }
    /// <summary>Material occurrences in depth-first source order; equal names never merge identities.</summary>
    public IReadOnlyList<AseModelMaterialMapping> Materials { get; }
}
