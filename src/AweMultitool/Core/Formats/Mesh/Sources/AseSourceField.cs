// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>One source-order ASE keyword and its immediate values, independent of successful geometry parsing.</summary>
internal sealed record AseSourceField(int Ordinal, int Offset, string Path, string Tag, string Values, bool Typed)
{
    /// <summary>The ordinal remains unique when labels, tags and geometry names repeat.</summary>
    internal string Identity => $"ase/tag/{Ordinal}";
}
