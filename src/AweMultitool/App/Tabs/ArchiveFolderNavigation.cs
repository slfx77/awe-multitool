// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Browsing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Slfx77.Multitool.WinUI.Browsing;
using Slfx77.Multitool.WinUI.Layout;
using Slfx77.Multitool.WinUI.Localization;

namespace AweMultitool;

/// <summary>Scopes the Assets listing to authored folders without owning its exact file or preview selection.</summary>
internal sealed class ArchiveFolderNavigation : IDisposable
{
    private const double FolderWidth = 224;
    private const double DockFoldersAtWidth = 952;
    private readonly SplitView _folderPane = new() { OpenPaneLength = FolderWidth };
    private readonly ToggleButton _folderToggle = new() { Visibility = Visibility.Collapsed };
    private readonly TreeView _folderTree = new() { SelectionMode = TreeViewSelectionMode.Single };
    private readonly TreeViewNode _folderRoot = new() { IsExpanded = true };
    private readonly Dictionary<TreeViewNode, string> _folderPaths = new();
    private readonly Dictionary<TreeViewNode, TreeViewNode> _folderParents = new();
    private readonly Dictionary<ArchiveCatalogEntry, string> _entryFolders = new(ReferenceEqualityComparer.Instance);
    private readonly BrowserLocationBar _location = new();
    private string _folderScope = string.Empty;
    private bool? _wideFolderPreference;
    private readonly Action _scopeChanged;
    private readonly Action _selectFolderContents;
    private bool _showingAssets;
    private bool _hasSource;
    private bool _rebuilding;
    private bool _folderPaneUpdating;
    private readonly long _folderOpenCallback;

    internal ArchiveFolderNavigation(BrowserFilterToolbar browserToolbar, BrowserWorkspace workspace,
        Action scopeChanged, Action selectFolderContents)
    {
        _scopeChanged = scopeChanged;
        _selectFolderContents = selectFolderContents;
        _folderToggle.Content = new FontIcon { Glyph = "\uE8B7", FontSize = 16 };
        UiText.Bind(_folderToggle, AutomationProperties.NameProperty, "Archive.ToggleFolders");
        UiText.Bind(_folderToggle, ToolTipService.ToolTipProperty, "Archive.ToggleFolders");
        AutomationProperties.SetAutomationId(_folderToggle, "Archive.Folders.Toggle");
        AutomationProperties.SetAutomationId(_folderTree, "Archive.Folders");
        UiText.Bind(_folderTree, AutomationProperties.NameProperty, "Archive.Folders");
        _folderToggle.Click += OnFolderToggle;
        _folderTree.SelectionChanged += OnFolderSelected;
        _location.UpRequested += OnUpRequested;
        _location.IncludeSubfoldersChanged += OnIncludeSubfoldersChanged;
        _location.SelectFolderContentsRequested += OnSelectFolderContents;
        _folderTree.RootNodes.Add(_folderRoot);
        _folderPane.Pane = _folderTree;
        _folderPane.Content = workspace;
        _folderPane.SizeChanged += OnFolderPaneSizeChanged;
        _folderOpenCallback = _folderPane.RegisterPropertyChangedCallback(SplitView.IsPaneOpenProperty,
            (_, _) => _folderToggle.IsChecked = _folderPane.IsPaneOpen);

        Toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Toolbar.ColumnDefinitions.Add(new ColumnDefinition());
        Toolbar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Toolbar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _folderToggle.VerticalAlignment = VerticalAlignment.Bottom;
        Toolbar.Children.Add(_folderToggle);
        Grid.SetColumn(browserToolbar, 1);
        Toolbar.Children.Add(browserToolbar);
        Grid.SetRow(_location, 1);
        Grid.SetColumnSpan(_location, 2);
        Toolbar.Children.Add(_location);
        _location.AcceleratorScope = workspace;
    }

    internal Grid Toolbar { get; } = new() { ColumnSpacing = 8 };
    internal FrameworkElement View => _folderPane;

    internal void Initialize(LocalizationController localization) => _location.Initialize(localization);

    internal void SetAssetsActive(bool active)
    {
        _showingAssets = active;
        UpdateFolderPane();
        UpdateLocation();
    }

    internal void SetRootLabel(string label)
    {
        _folderRoot.Content = label;
        UpdateLocation();
    }

    internal void SetEntries(IEnumerable<ArchiveCatalogEntry> entries, bool hasSource)
    {
        _rebuilding = true;
        try { RebuildFolders(entries); }
        finally { _rebuilding = false; }
        _hasSource = hasSource;
        UpdateFolderPane();
        UpdateLocation();
    }

    private void RebuildFolders(IEnumerable<ArchiveCatalogEntry> entries)
    {
        _folderScope = string.Empty;
        _folderRoot.Children.Clear();
        _folderPaths.Clear();
        _folderParents.Clear();
        _entryFolders.Clear();
        _folderPaths.Add(_folderRoot, string.Empty);
        var folders = new Dictionary<string, TreeViewNode>(StringComparer.Ordinal) { [string.Empty] = _folderRoot };
        foreach (var entry in entries)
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
                    _folderParents.Add(node, parent);
                    parent.Children.Add(node);
                }
                parent = node;
            }
            _entryFolders.Add(entry, path);
        }
        _folderTree.SelectedNode = _folderRoot;
    }

    internal bool Contains(ArchiveCatalogEntry entry) =>
        !_showingAssets || (_location.IncludeSubfolders ? ContainsDescendant(entry) :
            _entryFolders.TryGetValue(entry, out var path) && string.Equals(path, _folderScope, StringComparison.Ordinal));

    internal bool ContainsDescendant(ArchiveCatalogEntry entry) =>
        _entryFolders.TryGetValue(entry, out var path) && path.StartsWith(_folderScope, StringComparison.Ordinal);

    private void OnFolderSelected(TreeView sender, TreeViewSelectionChangedEventArgs args)
    {
        if (_rebuilding || sender.SelectedNode is not { } node ||
            !_folderPaths.TryGetValue(node, out var scope)) return;
        _folderScope = scope;
        UpdateLocation();
        _scopeChanged();
        if (_folderPane.DisplayMode == SplitViewDisplayMode.Overlay) _folderPane.IsPaneOpen = false;
    }

    private void UpdateLocation()
    {
        var available = _showingAssets && _hasSource;
        var node = _folderTree.SelectedNode ?? _folderRoot;
        _location.Location = available ? (_folderScope.Length == 0 ? FolderLabel(_folderRoot) : _folderScope.TrimEnd('/')) : "";
        _location.CanGoUp = available && _folderParents.ContainsKey(node);
        _location.UpDestination = _folderParents.TryGetValue(node, out var parent) ? FolderLabel(parent) : null;
        _location.IncludeSubfoldersVisible = available && node.Children.Count != 0;
        _location.SelectFolderContentsVisible = available;
        var children = available
            ? node.Children.OrderBy(FolderLabel, StringComparer.OrdinalIgnoreCase).ToArray()
            : [];
        _location.ShowChildLocations(children, FolderLabel, OpenFolder);
    }

    private static string FolderLabel(TreeViewNode node) => node.Content as string ?? string.Empty;

    private void OpenFolder(TreeViewNode node)
    {
        if (!_showingAssets || !_hasSource || !_folderPaths.ContainsKey(node)) return;
        if (_folderParents.TryGetValue(node, out var parent)) parent.IsExpanded = true;
        _folderTree.SelectedNode = node;
    }

    private void OnUpRequested(object? sender, EventArgs args)
    {
        if (_folderTree.SelectedNode is { } node && _folderParents.TryGetValue(node, out var parent))
        {
            OpenFolder(parent);
        }
    }

    private void OnSelectFolderContents(object? sender, EventArgs args)
    {
        if (_showingAssets && _hasSource) _selectFolderContents();
    }

    private void OnIncludeSubfoldersChanged(object? sender, EventArgs args) => _scopeChanged();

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
            var available = _showingAssets && _hasSource;
            _folderToggle.Visibility = _showingAssets ? Visibility.Visible : Visibility.Collapsed;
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

    public void Dispose()
    {
        _folderToggle.Click -= OnFolderToggle;
        _folderTree.SelectionChanged -= OnFolderSelected;
        _folderPane.SizeChanged -= OnFolderPaneSizeChanged;
        _folderPane.UnregisterPropertyChangedCallback(SplitView.IsPaneOpenProperty, _folderOpenCallback);
        _location.AcceleratorScope = null;
        _location.UpRequested -= OnUpRequested;
        _location.IncludeSubfoldersChanged -= OnIncludeSubfoldersChanged;
        _location.SelectFolderContentsRequested -= OnSelectFolderContents;
        _location.ShowChildLocations<TreeViewNode>([], FolderLabel, OpenFolder);
        _folderRoot.Children.Clear();
        _folderPaths.Clear();
        _folderParents.Clear();
        _entryFolders.Clear();
    }
}
