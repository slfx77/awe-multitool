using AweMultitool.Core.Formats.Script;

namespace AweMultitool.Core.Presentation.Scripts;

/// <summary>Retains a parsed table and its original file identity without depending on GUI rows.</summary>
/// <param name="Path">The source file path.</param>
/// <param name="DisplayName">The existing browser label.</param>
/// <param name="Table">The exact parsed table, including original line occurrences.</param>
internal sealed record ScriptTablePresentationSource(string Path, string DisplayName, ScriptTable Table);
