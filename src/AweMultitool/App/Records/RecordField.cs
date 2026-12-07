// SPDX-License-Identifier: 0BSD

namespace AweMultitool.Records;

/// <summary>One named value of a record, with optional child rows, a navigation target and a code presentation.</summary>
/// <remarks>
///     A plain immutable model. It holds display text and a host-defined target only, never a source, a reader or a
///     control, so the same value can be built on any thread and shown by <see cref="RecordView" /> later.
/// </remarks>
/// <param name="Name">The row's label. An empty name lets the value start where the names start.</param>
/// <param name="Value">The row's display value, or its summary when the row has children.</param>
public sealed record RecordField(string Name, string Value)
{
    /// <summary>Gets the rows shown under this one while it is expanded, in display order.</summary>
    /// <remarks>A row with children is drawn with a chevron and builds them on its first expansion.</remarks>
    public IReadOnlyList<RecordField> Children { get; init; } = [];

    /// <summary>Gets the host-defined navigation target. A non-null target draws the value as a link.</summary>
    /// <remarks>The view never inspects the object; it hands it back through <see cref="RecordView.LinkInvoked" />.</remarks>
    public object? LinkTarget { get; init; }

    /// <summary>Gets the optional tooltip and accessible help text of the link.</summary>
    public string? LinkToolTip { get; init; }

    /// <summary>Gets whether a row with children starts expanded.</summary>
    public bool IsExpandedByDefault { get; init; }

    /// <summary>Gets whether the value is code, drawn in a monospace block under the row's label.</summary>
    public bool IsCode { get; init; }
}
