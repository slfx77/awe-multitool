// SPDX-License-Identifier: 0BSD

namespace AweMultitool.Records;

/// <summary>The state of one expandable record row: expanded or not, and whether its child rows exist yet.</summary>
/// <remarks>Child rows are built once, on the first expansion of a row that started collapsed.</remarks>
/// <param name="expandedAtStart">Whether the row starts expanded, with its child rows built from the start.</param>
internal sealed class RecordRowExpansion(bool expandedAtStart)
{
    /// <summary>
    ///     The glyph of a collapsed row: Segoe Fluent Icons ChevronRight (U+E76C), the platform trees' own expand glyph.
    /// </summary>
    internal const string CollapsedGlyph = "";

    /// <summary>The glyph of an expanded row: Segoe Fluent Icons ChevronDown (U+E70D).</summary>
    internal const string ExpandedGlyph = "";

    /// <summary>Gets whether the row's child rows are shown.</summary>
    internal bool IsExpanded { get; private set; } = expandedAtStart;

    /// <summary>Gets whether the row's child rows exist: from the start for a row that starts expanded.</summary>
    internal bool IsContentBuilt { get; private set; } = expandedAtStart;

    /// <summary>Gets the glyph the row shows for its current state.</summary>
    internal string Glyph => IsExpanded ? ExpandedGlyph : CollapsedGlyph;

    /// <summary>Sets the state and reports whether the child rows must be built now.</summary>
    /// <param name="expanded">The requested state.</param>
    /// <param name="buildContent">True exactly once, on the first expansion of a row whose child rows were not built.</param>
    /// <returns>False when the row was already in the requested state.</returns>
    internal bool TrySet(bool expanded, out bool buildContent)
    {
        buildContent = false;
        if (expanded == IsExpanded)
        {
            return false;
        }

        IsExpanded = expanded;
        if (expanded && !IsContentBuilt)
        {
            IsContentBuilt = true;
            buildContent = true;
        }

        return true;
    }

    /// <summary>Names an expandable row for assistive technology by its visible text.</summary>
    /// <param name="name">The field's name.</param>
    /// <param name="value">The field's value or summary.</param>
    /// <returns>The field's name, followed by its value when it has one; the value alone for an unnamed field.</returns>
    internal static string AccessibleName(string name, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return name;
        }

        return string.IsNullOrWhiteSpace(name) ? value : $"{name} {value}";
    }
}
