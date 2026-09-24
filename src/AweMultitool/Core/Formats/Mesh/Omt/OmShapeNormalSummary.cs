// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Formats.Mesh.Omt;

/// <summary>Counts unusable authored directions without replacing, normalizing or discarding the original values.</summary>
public sealed record OmShapeNormalSummary(int NonFiniteNormals, int ZeroNormals, int NonFinitePolygonNormals,
    int ZeroPolygonNormals)
{
    /// <summary>Whether presentation needs an explicit policy for at least one original direction.</summary>
    public bool RequiresInterpretation => NonFiniteNormals != 0 || ZeroNormals != 0 ||
        NonFinitePolygonNormals != 0 || ZeroPolygonNormals != 0;
}
