using Slfx77.Multitool.Core.Inspection;

namespace AweMultitool.Core.Presentation.Scripts;

/// <summary>One titled group of a script object's record: its references or its properties, as display text.</summary>
/// <param name="Title">The section heading in the display language.</param>
/// <param name="Count">The number shown at the end of the heading, or null when the heading carries no count.</param>
/// <param name="Rows">
///     The rows in display order. A reference row has an empty name, its sentence as the value and the exact
///     occurrence it opens, or no target when it is display-only. A property row has a name, a value and no target.
/// </param>
internal sealed record ScriptObjectRecordSection(string Title, int? Count,
    IReadOnlyList<(string Name, string Value, InspectionTarget? Target)> Rows);
