// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Formats.Mesh.Omt;

/// <summary>Retains every legacy polygon declaration independently of preview boolean and material summaries.</summary>
public sealed record OmPolygonSourceMetadata(ushort TwoSidedFlag, ushort SelectedFlag, short PriorityKey,
    uint UserId, float CorrectSorting, float BackCorrectSorting, short SortReferencePoint,
    ushort LoadMaterialFlag, OmStreamLinkSource? MaterialLink);
