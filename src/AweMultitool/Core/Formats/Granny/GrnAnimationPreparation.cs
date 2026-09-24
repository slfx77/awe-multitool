// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Owned resolved clip channels and explicit unsupported-curve limitations without document mutation.</summary>
/// <param name="Animation">Prepared channels, or null when no supported channels are available.</param>
/// <param name="Limitations">Existing native-preview limitations in source traversal order.</param>
internal sealed record GrnAnimationPreparation(ModelSkeletalAnimation? Animation, IReadOnlyList<string> Limitations);
