using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;

namespace AweMultitool;

/// <summary>
///     What a row in a browser list shows, whatever kind of thing it stands for.
/// </summary>
/// <remarks>
///     <para>
///         One row type rather than a DataTemplateSelector: the list is flat and only one level deep, and a
///         single compiled template binds against a single <c>x:DataType</c> without needing the selector to
///         be resolvable from markup. Change notification lives here because the template's one-way chevron
///         binding compiles against this type, and a binding can only observe the type it binds.
///     </para>
///     <para>
///         <b>A binding that must update after the row is built has to be <c>Mode=OneWay</c></b> — <c>x:Bind</c>
///         is <c>OneTime</c> by default — and <see cref="OnPropertyChanged" /> must be raised on the UI thread.
///         Raising it from a background continuation throws <c>RPC_E_WRONG_THREAD</c>.
///     </para>
/// </remarks>
public abstract class ListRow : INotifyPropertyChanged
{
    public required string DisplayName { get; init; }

    public required string Summary { get; init; }

    /// <summary>True when this row belongs under the container above it.</summary>
    public virtual bool IsChildEntry => false;

    /// <summary>Expand/collapse chevron, blank for anything that does not expand.</summary>
    public virtual string ChevronGlyph => "";

    public virtual Visibility ChevronVisibility => Visibility.Collapsed;

    /// <summary>
    ///     A short word marking rows that are not ordinary live assets — <c>recovered</c> for something
    ///     carved out of free space, <c>loose</c> for a file shipped outside a container.
    /// </summary>
    public virtual string Badge => "";

    public Visibility BadgeVisibility =>
        Badge.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    public Thickness Indent => new(IsChildEntry ? 28 : 0, 6, 0, 6);

    public Visibility SummaryVisibility =>
        Summary.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>
///     A row that expands to reveal the rows beneath it.
/// </summary>
/// <remarks>
///     This overrides <see cref="ListRow.ChevronVisibility" /> — the property the item template actually
///     binds — rather than declaring a differently named one beside it. A container that declares its own
///     <c>ExpanderVisibility</c> instead inherits the base's <see cref="Visibility.Collapsed" /> and draws
///     no chevron at all, which is what the Models tab did before this type existed.
/// </remarks>
public abstract class ContainerRow : ListRow
{
    private bool _isExpanded;

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value)
            {
                return;
            }

            _isExpanded = value;

            // The chevron binds one-way, so the row only turns it if told these changed.
            OnPropertyChanged(nameof(IsExpanded));
            OnPropertyChanged(nameof(ChevronGlyph));
        }
    }

    /// <summary>How many rows this expands into; zero means there is nothing to open.</summary>
    public abstract int ChildCount { get; }

    public override string ChevronGlyph => _isExpanded ? "" : "";

    public override Visibility ChevronVisibility =>
        ChildCount > 0 ? Visibility.Visible : Visibility.Collapsed;
}