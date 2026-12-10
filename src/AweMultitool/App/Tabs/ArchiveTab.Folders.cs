using AweMultitool.Core.Browsing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Slfx77.Multitool.WinUI.Localization;

namespace AweMultitool;

public sealed partial class ArchiveTab
{
    private const double FolderWidth = 224;
    private const double DockFoldersAtWidth = 952;
    private readonly SplitView _folderPane = new() { OpenPaneLength = FolderWidth };
    private readonly ToggleButton _folderToggle = new() { Visibility = Visibility.Collapsed };
    private readonly TreeView _folderTree = new() { SelectionMode = TreeViewSelectionMode.Single };
    private readonly TreeViewNode _folderRoot = new() { IsExpanded = true };
    private readonly Dictionary<TreeViewNode, string> _folderPaths = new();
    private readonly Dictionary<ArchiveCatalogEntry, string> _entryFolders = new(ReferenceEqualityComparer.Instance);
    private string _folderScope = string.Empty;
    private bool? _wideFolderPreference;
    private bool _folderPaneUpdating;
    private long _folderOpenCallback;

    private void InitializeFolderNavigation(Grid root)
    {
        _folderToggle.Content = new FontIcon { Glyph = "\uE8B7", FontSize = 16 };
        UiText.Bind(_folderToggle, AutomationProperties.NameProperty, "Archive.ToggleFolders");
        UiText.Bind(_folderToggle, ToolTipService.ToolTipProperty, "Archive.ToggleFolders");
        AutomationProperties.SetAutomationId(_folderToggle, "Archive.Folders.Toggle");
        AutomationProperties.SetAutomationId(_folderTree, "Archive.Folders");
        UiText.Bind(_folderTree, AutomationProperties.NameProperty, "Archive.Folders");
        _folderToggle.Click += OnFolderToggle;
        _folderTree.SelectionChanged += OnFolderSelected;
        _folderTree.RootNodes.Add(_folderRoot);
        _folderPane.Pane = _folderTree;
        _folderPane.Content = _browserWorkspace;
        _folderPane.SizeChanged += OnFolderPaneSizeChanged;
        _folderOpenCallback = _folderPane.RegisterPropertyChangedCallback(SplitView.IsPaneOpenProperty,
            (_, _) => _folderToggle.IsChecked = _folderPane.IsPaneOpen);

        var toolbar = new Grid { ColumnSpacing = 8 };
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        toolbar.ColumnDefinitions.Add(new ColumnDefinition());
        _folderToggle.VerticalAlignment = VerticalAlignment.Bottom;
        toolbar.Children.Add(_folderToggle);
        Grid.SetColumn(_toolbar, 1);
        toolbar.Children.Add(_toolbar);
        root.Children.Add(toolbar);
        Grid.SetRow(_folderPane, 2);
        root.Children.Add(_folderPane);
    }

    private void RebuildFolders()
    {
        _folderScope = string.Empty;
        _folderRoot.Children.Clear();
        _folderPaths.Clear();
        _entryFolders.Clear();
        _folderRoot.Content = _localization?.Language.Catalog.GetString("Archive.AllFolders") ?? string.Empty;
        _folderPaths.Add(_folderRoot, string.Empty);
        var folders = new Dictionary<string, TreeViewNode>(StringComparer.Ordinal) { [string.Empty] = _folderRoot };
        foreach (var entry in _tiles.Keys)
        {
            var components = entry.OriginalPath.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
            var path = string.Empty;
            var parent = _folderRoot;
            for (var index = 0; index < components.Length - 1; index++)
            {
                path += components[index] + "/";
                if (!folders.TryGetValue(path, out var node))
                {
                    node = new TreeViewNode { Content = components[index] };
                    folders.Add(path, node);
                    _folderPaths.Add(node, path);
                    parent.Children.Add(node);
                }
                parent = node;
            }
            _entryFolders.Add(entry, path);
        }
        _folderTree.SelectedNode = _folderRoot;
        UpdateFolderPane();
    }

    private bool IsInSelectedFolder(ArchiveCatalogEntry entry) =>
        _showingAssets != true || _folderScope.Length == 0 ||
        (_entryFolders.TryGetValue(entry, out var path) && path.StartsWith(_folderScope, StringComparison.Ordinal));

    private void OnFolderSelected(TreeView sender, TreeViewSelectionChangedEventArgs args)
    {
        if (_disposed || _updatingSelection || sender.SelectedNode is not { } node ||
            !_folderPaths.TryGetValue(node, out var scope)) return;
        _folderScope = scope;
        ApplyFilter();
        if (_folderPane.DisplayMode == SplitViewDisplayMode.Overlay) _folderPane.IsPaneOpen = false;
    }

    private void OnFolderToggle(object sender, RoutedEventArgs args)
    {
        if (_folderPaneUpdating) return;
        _folderPane.IsPaneOpen = _folderToggle.IsChecked == true;
        if (_folderPane.DisplayMode == SplitViewDisplayMode.Inline)
            _wideFolderPreference = _folderPane.IsPaneOpen;
    }

    private void OnFolderPaneSizeChanged(object sender, SizeChangedEventArgs args) => UpdateFolderPane();

    private void UpdateFolderPane()
    {
        if (_folderPaneUpdating) return;
        _folderPaneUpdating = true;
        try
        {
            var available = _showingAssets == true && _source is not null;
            _folderToggle.Visibility = _showingAssets == true ? Visibility.Visible : Visibility.Collapsed;
            _folderToggle.IsEnabled = available;
            var mode = _folderPane.ActualWidth >= DockFoldersAtWidth
                ? SplitViewDisplayMode.Inline : SplitViewDisplayMode.Overlay;
            if (_folderPane.DisplayMode != mode)
            {
                _folderPane.IsPaneOpen = false;
                _folderPane.DisplayMode = mode;
            }
            if (!available || mode == SplitViewDisplayMode.Inline)
                _folderPane.IsPaneOpen = available && (_wideFolderPreference ?? true);
        }
        finally { _folderPaneUpdating = false; }
    }

    private void DisconnectFolderNavigation()
    {
        _folderToggle.Click -= OnFolderToggle;
        _folderTree.SelectionChanged -= OnFolderSelected;
        _folderPane.SizeChanged -= OnFolderPaneSizeChanged;
        _folderPane.UnregisterPropertyChangedCallback(SplitView.IsPaneOpenProperty, _folderOpenCallback);
        _entryFolders.Clear();
    }
}
