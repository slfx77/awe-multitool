// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Formats.Granny;

/// <summary>Retains a matched group's controller policy even when no source track binds to a bone.</summary>
/// <param name="SourceGroupIndex">The original group ordinal within its clip.</param>
/// <param name="AccumulationFlags">The unchanged source flags, independent of either initial placement.</param>
internal sealed record Gr2RetainedGroup(int SourceGroupIndex, int AccumulationFlags)
{
    /// <summary>Original root-motion fields from the matched group; null preserves unknown source metadata.</summary>
    internal Gr2RootMotionMetadata? RootMotion { get; init; }
}
