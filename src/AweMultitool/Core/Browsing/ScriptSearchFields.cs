using AweMultitool.Core.Formats.Level;

namespace AweMultitool.Core.Browsing;

/// <summary>Supplies AWE script-browser fields without owning matching, row identity or selection.</summary>
internal static class ScriptSearchFields
{
    /// <summary>Yields object captions and every authored property in the browser's existing short-circuit order.</summary>
    /// <param name="entity">The original parsed object; duplicate property names remain searchable.</param>
    /// <param name="displayName">The existing displayed object name.</param>
    /// <param name="summary">The existing displayed class/index summary.</param>
    /// <returns>Name, summary, then each property name and its invariant display value.</returns>
    /// <remarks>Values are formatted only when enumeration reaches them. Shared search can stop before an unused property.</remarks>
    internal static IEnumerable<string> ForObject(GamObject entity, string displayName, string summary)
    {
        yield return displayName;
        yield return summary;
        foreach (var property in entity.Properties)
        {
            yield return property.Name;
            yield return property.Display();
        }
    }

    /// <summary>Yields only a line's existing displayed text, including its current empty-line fallback.</summary>
    /// <param name="displayText">The exact text shown by the native row.</param>
    /// <returns>One field; line indices, byte metadata and row summaries are not added to matching.</returns>
    internal static IEnumerable<string> ForLine(string displayText)
    {
        yield return displayText;
    }
}
