// SPDX-License-Identifier: 0BSD
using System.Globalization;
using AweMultitool.Core.Formats.Omt;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Selects one original shape occurrence without confusing duplicate names or database identifiers.</summary>
public static class OmtModelSelection
{
    /// <summary>The application option carrying the zero-based ordinal among all original directory entries.</summary>
    public const string OptionName = "omt-shape-ordinal";

    /// <summary>Selects an explicit original occurrence or the container's sole shape.</summary>
    /// <param name="directory">The complete strict directory before extraction-name projection.</param>
    /// <param name="options">Captured application options, independent of display state.</param>
    /// <returns>The exact shape entry belonging to this directory.</returns>
    /// <exception cref="ArgumentException">An explicit ordinal is malformed or does not address a shape.</exception>
    /// <exception cref="NotSupportedException">There is no shape, or several shapes require explicit selection.</exception>
    public static OmtSourceDirectoryEntry Select(OmtDirectory directory, IReadOnlyDictionary<string, string> options)
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(options);
        if (!directory.IsStrictSourceRead) throw new ArgumentException("Model selection requires an original strict directory.", nameof(directory));
        if (options.TryGetValue(OptionName, out var text))
        {
            if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var ordinal) ||
                ordinal < 0 || ordinal >= directory.SourceEntries.Count ||
                directory.SourceEntries[ordinal].Type != OmtFile.ShapeType)
                throw new ArgumentException("--omt-shape-ordinal must identify a zero-based original 3DSh directory entry.", nameof(options));
            return directory.SourceEntries[ordinal];
        }
        OmtSourceDirectoryEntry? selected = null;
        foreach (var entry in directory.SourceEntries)
        {
            if (entry.Type != OmtFile.ShapeType) continue;
            if (selected is not null)
                throw new NotSupportedException(string.Create(CultureInfo.InvariantCulture, $"The OMT container has several shapes. Supply --omt-shape-ordinal using its original directory entry ordinal. First choices: {selected.Ordinal} (ID {selected.Id}), {entry.Ordinal} (ID {entry.Id}). Names and IDs are not unique identities."));
            selected = entry;
        }
        return selected ?? throw new NotSupportedException("The OMT container contains no 3DSh model entries.");
    }
}
