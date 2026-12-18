// SPDX-License-Identifier: 0BSD
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Localization;
using Slfx77.Multitool.WinUI.Layout;
using Slfx77.Multitool.WinUI.Localization;

namespace AweMultitool;

/// <summary>
///     The location bar over an Assets tab that lists one kind across its source (design p-aa2): the source's name, what
///     the tab is narrowed to, and the tab's own commands at the end. It follows the tab's folder text.
/// </summary>
internal sealed class AssetTabLocation : IDisposable
{
    private readonly LocalizationController _localization;
    private readonly TextBlock _folder;
    private readonly string _noteKey;
    private readonly long _folderToken;

    /// <summary>Puts the bar over the tab's layout.</summary>
    /// <param name="localization">The window's localization owner, borrowed.</param>
    /// <param name="layout">The tab's asset layout.</param>
    /// <param name="folder">The tab's folder text, which holds the opened path.</param>
    /// <param name="noteKey">The catalog key of what the tab is narrowed to.</param>
    /// <param name="commands">The tab's own commands, moved out of their former bar, or null.</param>
    internal AssetTabLocation(LocalizationController localization, AssetBrowserLayout layout, TextBlock folder, string noteKey,
        UIElement? commands)
    {
        _localization = localization;
        _folder = folder;
        _noteKey = noteKey;
        if (commands is FrameworkElement { Parent: Panel owner } element) owner.Children.Remove(element);
        Bar.Commands = commands;
        Bar.Up.IsEnabled = false;
        AutomationProperties.SetAutomationId(Bar.Path, "Browser.Location");
        _folderToken = folder.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) => Refresh());
        localization.Language.Changed += OnLanguageChanged;
        layout.LocationBar = Bar;
        Refresh();
    }

    /// <summary>The bar, for the layout's location row.</summary>
    internal AssetLocationBar Bar { get; } = new();

    private void OnLanguageChanged(object? sender, EventArgs args) => Refresh();

    private void Refresh()
    {
        var language = _localization.Language;
        Bar.Note = language.GetString(_noteKey);
        var up = SharedStrings.Create(language.Culture, language.IsPseudoLocalized).GetString("Browser.Up");
        AutomationProperties.SetName(Bar.Up, up);
        ToolTipService.SetToolTip(Bar.Up, up);
        var path = _folder.Text.TrimEnd('\\', '/');
        var name = Path.GetFileName(path);
        if (name.Length == 0) name = path;
        Bar.Show<string>(name.Length == 0 ? [] : [name], static step => step, static _ => { });
        Bar.Up.IsEnabled = false;
    }

    public void Dispose()
    {
        _localization.Language.Changed -= OnLanguageChanged;
        _folder.UnregisterPropertyChangedCallback(TextBlock.TextProperty, _folderToken);
    }
}
