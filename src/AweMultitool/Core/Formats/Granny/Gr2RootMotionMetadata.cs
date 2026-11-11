// SPDX-License-Identifier: 0BSD
using System.Numerics;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Retains original group root-motion fields without interpreting or dereferencing their records.</summary>
/// <param name="LoopTranslation">The three stored Float32 values, including non-finite values and signed zero.</param>
/// <param name="PeriodicLoop">The relocated periodic-loop address, or the original null pointer.</param>
/// <param name="HasRootMotionMember">Whether the recognized source schema contains the RootMotion member.</param>
/// <param name="RootMotion">The relocated root-motion address, or null for an absent member or original null pointer.</param>
internal sealed record Gr2RootMotionMetadata(
    Vector3 LoopTranslation,
    Gr2Address? PeriodicLoop,
    bool HasRootMotionMember,
    Gr2Address? RootMotion)
{
    /// <summary>Qualified SDK conversion behavior; unknown by default and independent of original member presence.</summary>
    internal Gr2RootMotionConversion Conversion { get; init; }
}
