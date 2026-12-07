// SPDX-License-Identifier: 0BSD

using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace AweMultitool.Records;

/// <summary>The row bands of one record section: each row's place in the banding and the border that shows it.</summary>
/// <remarks>Rows built later, under a row a person expands, join the same section so the stripes stay continuous.</remarks>
internal sealed class RecordSectionBands
{
    private readonly List<(RecordBandNode Node, Border Band)> _bands = [];

    /// <summary>Gets the section's top rows in display order; each node carries the rows built under it.</summary>
    internal List<RecordBandNode> Rows { get; } = [];

    /// <summary>Registers the border behind one row, at any depth of the section.</summary>
    /// <param name="node">The row's place in the banding, already added to its parent's rows.</param>
    /// <param name="band">The border spanning the row.</param>
    internal void Add(RecordBandNode node, Border band)
    {
        _bands.Add((node, band));
    }

    /// <summary>Shades every second visible row again, after the section is built and after every fold.</summary>
    /// <param name="shade">The brush of a shaded row; unshaded rows are cleared.</param>
    internal void Apply(Brush shade)
    {
        RecordRowBanding.Assign(Rows);
        foreach (var (node, band) in _bands)
        {
            band.Background = node.IsShaded ? shade : null;
        }
    }
}
