// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Core.Operations;

/// <summary>Identifies one OMT shape and its container-local companions without preparing an isolated temporary file.</summary>
/// <param name="Source">The original catalog owner, borrowed until preparation finishes.</param>
/// <param name="Reference">The exact shape occurrence; names and chunk IDs cannot substitute for this identity.</param>
/// <param name="IncludeCollision">Whether to retain geometry with negative or absent material links, matching Models.</param>
/// <remarks>The caller retains the browser lease and supplies its cancellation lifetime. The returned preparation
/// owns its geometry and images; it does not retain the source or reopen companion paths later.</remarks>
internal sealed record ArchiveModelPreviewRequest(
    OmtAssetSource Source, AssetReference Reference, bool IncludeCollision = false);
