// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Formats.Granny;

/// <summary>One joined Granny 1 geometry binding, retaining its borrowed source records.</summary>
/// <param name="MeshId">One-based model binding ordinal used by existing presentation labels.</param>
/// <param name="PositionRecord">Deformable position table.</param>
/// <param name="NormalRecord">Optional render-vertex normal table.</param>
/// <param name="PrimaryTexCoordRecord">Optional first UV table.</param>
/// <param name="SecondaryTexCoordRecord">Optional second UV table selected by dual-channel topology.</param>
/// <param name="TopologyRecord">Paired position and render-vertex triangle indices.</param>
/// <param name="UvIndexRecord">Declared triangle count and corner UV indices.</param>
/// <param name="SkinRecord">Per-position palette influences.</param>
/// <param name="SkinBones">Resolved palette-to-bone indices.</param>
/// <param name="MaterialIndex">Zero-based joined material index.</param>
internal sealed record GrnMeshSource(int MeshId, GrannyRecord PositionRecord, GrannyRecord? NormalRecord,
    GrannyRecord? PrimaryTexCoordRecord, GrannyRecord? SecondaryTexCoordRecord, GrannyRecord TopologyRecord,
    GrannyRecord UvIndexRecord, GrannyRecord SkinRecord, int[] SkinBones, int MaterialIndex);
