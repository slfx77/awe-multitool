// SPDX-License-Identifier: 0BSD

using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace AweMultitool.Records;

/// <summary>The expand control of one record row: a button without chrome that spans the row behind its texts.</summary>
/// <remarks>
///     Tab reaches it, Enter and Space click it, a pointer click anywhere on the row reaches it, and assistive
///     technology sees an expandable button named by the row's text.
/// </remarks>
internal sealed class RecordRowExpander : Button
{
    // The button template's hover and pressed fills, cleared on this control only, so the row looks the same at
    // rest, under the pointer and when pressed. Keyboard focus keeps the platform's focus rectangle.
    private static readonly string[] ClearedChromeKeys =
    [
        "ButtonBackgroundPointerOver",
        "ButtonBackgroundPressed",
        "ButtonBorderBrushPointerOver",
        "ButtonBorderBrushPressed"
    ];

    private readonly Action<bool, bool> _apply;
    private readonly RecordRowExpansion _state;

    /// <summary>Creates the expander of one row, named by the row's visible text.</summary>
    /// <param name="state">The row's expansion state, shared with the code that draws the row.</param>
    /// <param name="accessibleName">The row's accessible name: the field's name, then its value when it has one.</param>
    /// <param name="apply">Called with (expanded, build child rows) after every change of state.</param>
    /// <exception cref="ArgumentNullException">The state or the callback is null.</exception>
    internal RecordRowExpander(RecordRowExpansion state, string accessibleName, Action<bool, bool> apply)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(apply);
        _state = state;
        _apply = apply;
        var clear = new SolidColorBrush(Colors.Transparent);
        Background = clear;
        BorderThickness = new Thickness(0);
        Padding = new Thickness(0);
        MinWidth = 0;
        MinHeight = 0;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Stretch;
        foreach (var key in ClearedChromeKeys)
        {
            Resources[key] = clear;
        }

        AutomationProperties.SetName(this, accessibleName ?? string.Empty);
        Click += OnClick;
    }

    /// <summary>Gets whether the row's child rows are shown.</summary>
    internal bool IsExpanded => _state.IsExpanded;

    /// <summary>Expands or collapses the row; a request for the current state changes nothing.</summary>
    /// <param name="expanded">The requested state.</param>
    internal void SetExpanded(bool expanded)
    {
        if (!_state.TrySet(expanded, out var buildContent))
        {
            return;
        }

        _apply(expanded, buildContent);
        if (FrameworkElementAutomationPeer.FromElement(this) is RecordRowExpanderAutomationPeer peer)
        {
            peer.RaiseExpandCollapseStateChanged(!expanded, expanded);
        }
    }

    /// <summary>Creates a button peer that adds the expand and collapse pattern.</summary>
    /// <returns>The peer assistive technology uses for this row.</returns>
    protected override AutomationPeer OnCreateAutomationPeer()
    {
        return new RecordRowExpanderAutomationPeer(this);
    }

    /// <summary>Toggles the row for a pointer click, Enter or Space.</summary>
    /// <param name="sender">This expander.</param>
    /// <param name="args">The click notification.</param>
    private void OnClick(object sender, RoutedEventArgs args)
    {
        SetExpanded(!_state.IsExpanded);
    }
}
