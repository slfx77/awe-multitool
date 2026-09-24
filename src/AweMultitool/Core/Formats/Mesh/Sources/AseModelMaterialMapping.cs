// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Maps an exact source material occurrence, including nested submaterial indices.</summary>
public sealed class AseModelMaterialMapping
{
    /// <summary>Copies a path whose first index selects the top-level material and later indices select children.</summary>
    public AseModelMaterialMapping(IEnumerable<int> sourcePath, int materialIndex)
    {
        SourcePath = Array.AsReadOnly(sourcePath.ToArray());
        MaterialIndex = materialIndex;
    }

    /// <summary>The original material-list and submaterial-list ordinal path.</summary>
    public IReadOnlyList<int> SourcePath { get; }
    /// <summary>The corresponding document material index.</summary>
    public int MaterialIndex { get; }
}
