// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Records one ordinal mesh-object pairing and the existing area check without changing either source.</summary>
/// <param name="OriginalObjectIndex">The exact original object index, including preceding empty or rig objects.</param>
/// <param name="DonorObjectIndex">The corresponding donor object index among mesh-bearing objects.</param>
/// <param name="CanBorrowSurface">Whether the donor's base snapshot actually supplies a complete UV face domain.</param>
/// <param name="CanAdoptTopology">Whether the existing nonzero area ratio lies strictly between 0.98 and 1.02.</param>
/// <param name="OriginalArea">The original float-area result, or null for nonfinite arithmetic.</param>
/// <param name="DonorAreaOnOriginalPoints">The donor triangles measured on original points, never on donor positions.</param>
/// <param name="Reason">The source interpretation or limitation; it is not an exact-rendering claim.</param>
public sealed record AseModelDonorObjectMapping(int OriginalObjectIndex, int DonorObjectIndex,
    bool CanBorrowSurface, bool CanAdoptTopology, float? OriginalArea, float? DonorAreaOnOriginalPoints, string Reason);
