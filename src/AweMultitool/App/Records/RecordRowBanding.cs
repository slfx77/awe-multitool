// SPDX-License-Identifier: 0BSD

namespace AweMultitool.Records;

/// <summary>Decides which rows of a record section are shaded.</summary>
/// <remarks>
///     Shading alternates over the rows a reader sees in a section, top to bottom, rows of an open list included.
///     The first row under a heading is unshaded. The assignment is made again whenever a list opens or closes, so
///     two neighbors never share a shade.
/// </remarks>
internal static class RecordRowBanding
{
    /// <summary>A shaded row's band: the primary text color at this opacity over the panel.</summary>
    internal const double RowBandOpacity = 0.05;

    /// <summary>A section heading's band: the primary text color at this opacity over the panel.</summary>
    internal const double SectionHeaderOpacity = 0.12;

    /// <summary>Tells whether the visible row at this ordinal of its section (0 first) is shaded: every second row.</summary>
    /// <param name="ordinal">The row's position among the section's visible rows.</param>
    /// <returns>True for the second, fourth and every further even-numbered visible row.</returns>
    internal static bool IsShaded(int ordinal) => ordinal % 2 == 1;

    /// <summary>Assigns shades to a section's rows in display order, skipping rows hidden under a folded row.</summary>
    /// <param name="rows">The section's top rows; each carries the rows built under it.</param>
    /// <returns>The number of rows visible now.</returns>
    /// <exception cref="ArgumentNullException">The row list is null.</exception>
    /// <remarks>Hidden rows are left unshaded. The walk keeps its own stack, so deep nesting cannot exhaust the thread's.</remarks>
    internal static int Assign(IReadOnlyList<RecordBandNode> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var ordinal = 0;
        var pending = new Stack<(RecordBandNode Node, bool Visible)>();
        for (var index = rows.Count - 1; index >= 0; index--)
        {
            pending.Push((rows[index], true));
        }

        while (pending.Count > 0)
        {
            var (node, visible) = pending.Pop();
            node.IsShaded = visible && IsShaded(ordinal);
            if (visible)
            {
                ordinal++;
            }

            var childrenVisible = visible && node.IsExpanded;
            for (var index = node.Children.Count - 1; index >= 0; index--)
            {
                pending.Push((node.Children[index], childrenVisible));
            }
        }

        return ordinal;
    }
}
