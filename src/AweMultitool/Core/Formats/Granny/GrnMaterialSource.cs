// SPDX-License-Identifier: 0BSD
using System.Numerics;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Existing interpreted material factors before canvas preparation.</summary>
/// <param name="BaseColor">The parsed finite factor, including the existing fallback for nonfinite source factors.</param>
/// <param name="TextureSlot">Optional zero-based original texture slot.</param>
internal sealed record GrnMaterialSource(Vector4 BaseColor, int? TextureSlot);
