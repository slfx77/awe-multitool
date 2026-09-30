// SPDX-License-Identifier: 0BSD
using System.Numerics;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Retains the original 0506 bind values without normalizing rotation or projecting scale/shear.</summary>
/// <param name="ParentIndex">The original unsigned parent word, including self references and invalid indices.</param>
/// <param name="Position">The three source position components, preserving their Float32 bits.</param>
/// <param name="Orientation">The four source XYZW components, without normalization or sign changes.</param>
/// <param name="ScaleShear">The complete signed source 3x3 in row-major order, with an identity affine border.</param>
internal readonly record struct GrnRawBindFrame(
    uint ParentIndex, Vector3 Position, Quaternion Orientation, Matrix4x4 ScaleShear);
