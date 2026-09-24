// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Maps one original geometry object and its consecutive face runs to document indices.</summary>
public sealed class AseModelObjectMapping
{
    /// <summary>Copies the primitive map for one parser object without using its name as identity.</summary>
    public AseModelObjectMapping(int sourceObjectIndex, int nodeIndex, int? meshIndex,
        IEnumerable<AseModelPrimitiveMapping> primitives)
    {
        SourceObjectIndex = sourceObjectIndex;
        NodeIndex = nodeIndex;
        MeshIndex = meshIndex;
        Primitives = Array.AsReadOnly(primitives.ToArray());
    }

    /// <summary>The original index in AseScene.Objects.</summary>
    public int SourceObjectIndex { get; }
    /// <summary>The exact document node index, including empty and rig-named objects.</summary>
    public int NodeIndex { get; }
    /// <summary>The optional mesh index; source objects without faces remain nodes.</summary>
    public int? MeshIndex { get; }
    /// <summary>Face runs in original order, without material sorting.</summary>
    public IReadOnlyList<AseModelPrimitiveMapping> Primitives { get; }
}
