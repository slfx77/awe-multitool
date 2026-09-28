// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Operations;

/// <summary>Identifies one completed output and its original scene-record occurrence.</summary>
/// <param name="Destination">The actual published PNG path; repeated tile maps may use the same path.</param>
/// <param name="Kind">The authored walk-grid or tile-map representation.</param>
/// <param name="RecordOffset">The source-relative byte offset of the original record.</param>
internal sealed record SceneGridExportOutput(string Destination, SceneGridExportKind Kind, int RecordOffset);
