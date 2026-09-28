using System.Globalization;
using AweMultitool.Core.Presentation.Scripts;

namespace AweMultitool;

/// <summary>Retains the original selected script row while exposing copied cells to Shared's native table.</summary>
internal abstract class ScriptItemRow : ListRow
{
    /// <summary>The immutable source-specific cells; sorting never replaces the row's parsed source identity.</summary>
    public required ScriptItemTableProjection Columns { get; init; }

    /// <summary>The original index formatted independently of language for its cell and accessible tooltip.</summary>
    public string SourceIndexText => Columns.SourceIndex.ToString(CultureInfo.InvariantCulture);

    /// <summary>Sorts declared byte counts numerically and other schema values by their original text.</summary>
    public object ValueSortKey => Columns.NumericValue is { } number ? number : Columns.Value;

    /// <summary>Sorts field counts numerically and remaining detail cells by their invariant source text.</summary>
    public object DetailSortKey => Columns.NumericDetail is { } number ? number : Columns.Detail;
}
