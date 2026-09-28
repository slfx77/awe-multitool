using System.Globalization;
using AweMultitool.Core.Formats.Gen4;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Script;

namespace AweMultitool.Core.Presentation.Scripts;

/// <summary>Copies native table cells from original parsed rows without changing source order, identity or text.</summary>
internal sealed class ScriptItemTableProjection
{
    /// <summary>Captures one schema's cells and optional numeric sort values without retaining a source owner.</summary>
    private ScriptItemTableProjection(ScriptItemTableKind kind, int sourceIndex, string name, string value,
        string detail, int? numericValue = null, int? numericDetail = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sourceIndex);
        Kind = kind;
        SourceIndex = sourceIndex;
        Name = name;
        Value = value;
        Detail = detail;
        NumericValue = numericValue;
        NumericDetail = numericDetail;
    }

    /// <summary>The parsed source schema; it is independent of display language.</summary>
    internal ScriptItemTableKind Kind { get; }
    /// <summary>The original entity, table-line or parsed-row index, never the sorted display position.</summary>
    public int SourceIndex { get; }
    /// <summary>The original entity tag, decoded text, definition key or script text, including empty values.</summary>
    public string Name { get; }
    /// <summary>The original class code, invariant byte count, definition value or parsed verb.</summary>
    public string Value { get; }
    /// <summary>The engine class, invariant field count, resolved definition value or label/command/text syntax token.</summary>
    public string Detail { get; }
    /// <summary>The numeric byte count for table lines; absent for other schemas.</summary>
    public int? NumericValue { get; }
    /// <summary>The numeric field count for table lines; absent for other schemas.</summary>
    public int? NumericDetail { get; }

    /// <summary>Projects an entity's original ordinal, tag and class facts without resolving additional game data.</summary>
    /// <param name="index">Original entity-array index.</param><param name="entity">Borrowed parsed entity.</param>
    /// <param name="engineClass">Existing class-table resolution, or null when unregistered.</param>
    /// <returns>Immutable cells; an unregistered engine class remains empty for localized presentation.</returns>
    /// <exception cref="ArgumentNullException">The entity is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The index is negative.</exception>
    internal static ScriptItemTableProjection ForEntity(int index, GamObject entity, string? engineClass)
    {
        ArgumentNullException.ThrowIfNull(entity);
        return new(ScriptItemTableKind.Entity, index, entity.Tag, entity.ClassCode, engineClass ?? string.Empty);
    }

    /// <summary>Preserves decoded line text and declared byte count while providing numeric sorting.</summary>
    /// <param name="line">The original table line, including its source index and tab-separated fields.</param>
    /// <returns>Immutable cells without substituting an empty-line label into original text.</returns>
    /// <exception cref="ArgumentNullException">The line is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The source index is negative.</exception>
    internal static ScriptItemTableProjection ForLine(ScriptLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return new(ScriptItemTableKind.TableLine, line.Index, line.Text,
            line.ByteCount.ToString(CultureInfo.InvariantCulture), line.Fields.Count.ToString(CultureInfo.InvariantCulture),
            line.ByteCount, line.Fields.Count);
    }

    /// <summary>Keeps each authored definition entry distinct from its file's last-wins resolved value.</summary>
    /// <param name="index">Original authored entry index.</param><param name="key">Exact source key.</param>
    /// <param name="value">Exact authored value.</param><param name="resolvedValue">The parsed file's resolved value for this key.</param>
    /// <returns>Immutable cells retaining duplicate keys and original whitespace.</returns>
    /// <exception cref="ArgumentNullException">A key or value is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The index is negative.</exception>
    internal static ScriptItemTableProjection ForDefinition(int index, string key, string value, string resolvedValue)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(resolvedValue);
        return new(ScriptItemTableKind.Definition, index, key, value, resolvedValue);
    }

    /// <summary>Projects existing script syntax classification without inventing execution or reference semantics.</summary>
    /// <param name="index">Parsed row index, not a physical source line number.</param>
    /// <param name="line">The original parsed row and its exact raw text.</param>
    /// <returns>Immutable text/verb cells and an invariant label, command or text classification. The command token
    /// identifies a parsed non-label verb row; it does not claim that the engine recognizes that verb.</returns>
    /// <exception cref="ArgumentNullException">The row is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The index is negative.</exception>
    internal static ScriptItemTableProjection ForScript(int index, Gen4ScriptLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var classification = line switch
        {
            { IsLabel: true } => "label",
            { Verb: not null } => "command",
            _ => "text"
        };
        return new(ScriptItemTableKind.Script, index, line.Raw, line.Verb ?? string.Empty,
            classification);
    }
}
