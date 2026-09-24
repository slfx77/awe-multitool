// SPDX-License-Identifier: 0BSD
using System.Numerics;

namespace AweMultitool.Core.Formats.Mesh.Omt;

/// <summary>Retains an authored OMT color triple without quantization or a color-space assumption.</summary>
/// <param name="Red">The original unsigned 16-bit red channel.</param>
/// <param name="Green">The original unsigned 16-bit green channel.</param>
/// <param name="Blue">The original unsigned 16-bit blue channel.</param>
public readonly record struct OmMaterialRgb16(ushort Red, ushort Green, ushort Blue)
{
    /// <summary>Derives the existing preview's normalized channels without changing the stored integers.</summary>
    /// <returns>The three authored channels divided by 65535, without transfer-function conversion.</returns>
    internal Vector3 Normalize() => new(Red / 65535f, Green / 65535f, Blue / 65535f);
}
