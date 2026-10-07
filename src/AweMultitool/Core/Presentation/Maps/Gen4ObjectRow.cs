using System.Globalization;
using AweMultitool.Core.Formats.Gen4;
using Slfx77.Multitool.Core.Inspection;

namespace AweMultitool.Core.Presentation.Maps;

/// <summary>Copies one original generation-four object into a table row without owning its source or navigation.</summary>
internal sealed class Gen4ObjectRow
{
    private readonly string _decimalOffset;

    /// <summary>Retains the exact inspection occurrence while copying immutable source cells.</summary>
    /// <param name="entity">The parsed object, including authored duplicate properties.</param>
    /// <param name="target">Its original object ordinal in the current map domain.</param>
    /// <exception cref="ArgumentNullException">The object or target is null.</exception>
    internal Gen4ObjectRow(LevelObject entity, InspectionTarget target)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(target);
        Offset = entity.Offset;
        OffsetLabel = string.Create(CultureInfo.InvariantCulture, $"0x{Offset:X}");
        _decimalOffset = Offset.ToString(CultureInfo.InvariantCulture);
        Name = entity.Name.Length == 0 ? "object " + OffsetLabel : entity.Name;
        ClassName = entity.ClassName;
        Code = entity.Code;
        PropertyCount = entity.Properties.Count;
        Target = target;
    }

    /// <summary>Gets the authored name, or the existing hexadecimal object-offset fallback when empty.</summary>
    public string Name { get; }

    /// <summary>Gets the complete authored engine class chain without interpreting inheritance.</summary>
    public string ClassName { get; }

    /// <summary>Gets the original four-character record code.</summary>
    public string Code { get; }

    /// <summary>Gets the source byte offset for numeric sorting.</summary>
    public int Offset { get; }

    /// <summary>Gets the invariant hexadecimal source offset used in the table and unnamed-object fallback.</summary>
    public string OffsetLabel { get; }

    /// <summary>Gets the authored property count, including duplicate keys.</summary>
    public int PropertyCount { get; }

    /// <summary>Gets the exact source-domain target, independent of display order, filtering or marker visibility.</summary>
    public InspectionTarget Target { get; }

    /// <summary>Matches literal text in source cells without changing row order or identity.</summary>
    /// <param name="query">An untrimmed ordinal case-insensitive query; null or whitespace shows every object.</param>
    /// <returns>Whether the name, class, code or hexadecimal/decimal source offset contains the query.</returns>
    internal bool Matches(string? query) => string.IsNullOrWhiteSpace(query) ||
        Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        ClassName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        Code.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        OffsetLabel.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        _decimalOffset.Contains(query, StringComparison.OrdinalIgnoreCase);
}
