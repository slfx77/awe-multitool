// SPDX-License-Identifier: 0BSD
using System.ComponentModel;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Localization;

namespace AweMultitool;

/// <summary>Retains exact shape identity while refreshing a native selector's caption in place.</summary>
public sealed class ArchiveModelShapeChoice : INotifyPropertyChanged
{
    /// <summary>Captures one immutable source descriptor without opening or owning its container.</summary>
    /// <param name="shape">The original all-directory occurrence, name and signed ID.</param>
    /// <param name="catalog">The current window display strings.</param>
    internal ArchiveModelShapeChoice(ArchiveModelShape shape, IStringCatalog catalog)
    {
        Shape = shape;
        RefreshCaption(catalog);
    }

    /// <summary>The immutable source descriptor, independent of localized text.</summary>
    internal ArchiveModelShape Shape { get; }

    /// <summary>The complete localized caption used by both closed and virtualized native selector items.</summary>
    public string Caption { get; private set; } = string.Empty;

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Updates presentation only; the selected item object and source descriptor remain unchanged.</summary>
    /// <param name="catalog">The new window display strings, applied on the UI thread.</param>
    internal void RefreshCaption(IStringCatalog catalog)
    {
        var name = string.IsNullOrWhiteSpace(Shape.Name) ? catalog.GetString("Archive.Shape.Unnamed") : Shape.Name;
        var caption = catalog.Format("Archive.Shape.Caption", name, Shape.Id, Shape.Ordinal);
        if (StringComparer.Ordinal.Equals(Caption, caption)) return;
        Caption = caption;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Caption)));
    }
}
