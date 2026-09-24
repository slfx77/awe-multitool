// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Identifies a consecutive original face range represented by one draw primitive.</summary>
public sealed record AseModelPrimitiveMapping(int PrimitiveIndex, int FirstSourceFace, int SourceFaceCount,
    int SourceMaterialId, int? MaterialIndex);
