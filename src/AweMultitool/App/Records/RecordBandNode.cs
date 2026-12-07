// SPDX-License-Identifier: 0BSD

namespace AweMultitool.Records;

/// <summary>One row's place in the banding of its section: its fold state, the rows under it and its current shade.</summary>
/// <remarks>Holds no control, so <see cref="RecordRowBanding" /> can be checked without a window.</remarks>
internal sealed class RecordBandNode
{
    /// <summary>Gets or sets whether the rows under this one are shown.</summary>
    internal bool IsExpanded { get; set; }

    /// <summary>Gets the rows under this one in display order; empty until they are built.</summary>
    internal List<RecordBandNode> Children { get; } = [];

    /// <summary>Gets or sets whether this row is shaded after the last assignment; false while it is hidden.</summary>
    internal bool IsShaded { get; set; }
}
