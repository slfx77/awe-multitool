// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Core.Browsing;

/// <summary>Groups a model source's complete scan-time occurrences independently of expanded browser rows.</summary>
/// <param name="SourcePath">The original loose-model or OMT container path, compared by the source's path policy.</param>
/// <param name="Items">Exact request handles for the loose model or every eligible OMT directory occurrence.</param>
internal sealed record ModelCheckSource(string SourcePath, IReadOnlyList<ModelPreviewRequest> Items);
