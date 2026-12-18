// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Browsing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Localization;
using Slfx77.Multitool.WinUI.Browsing;
using Slfx77.Multitool.WinUI.Layout;
using Slfx77.Multitool.WinUI.Localization;

namespace AweMultitool;

/// <summary>
///     The Files page's folder tree (Shared <see cref="AssetTreePane" />, a three-state check on every folder) and
///     breadcrumb, which list the gallery's folder or an opened archive.
/// </summary>
internal sealed class ArchiveFolderNavigation : IDisposable
{
    private const string FolderGlyph = "";
    private readonly AssetTreePane _tree = new();
    private readonly AssetLocationBar _location = new();
    private readonly Dictionary<ArchiveCatalogEntry, ArchiveFolder> _entryFolders = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<ArchiveFolder> _folderSet = new(ReferenceEqualityComparer.Instance);
    private readonly AssetResultsView _results;
    private readonly FolderSource _source;
    private readonly Action _scopeChanged;
    private readonly Action _selectFolderContents;
    private readonly Action<ArchiveCatalogEntry> _openArchive;
    private LocalizationController? _localization;
    private ArchiveFolder _root = new(string.Empty, string.Empty, null);
    private ArchiveFolder _scope;
    private AssetCheckSelection<object>? _checks;
    private IReadOnlyList<ArchiveCatalogEntry> _archives = [];
    private ArchiveCatalogEntry? _archive;
    private bool _showingAssets;
    private bool _hasSource;
    private bool _bound;

    /// <summary>Drives the layout's folder tree and location bar.</summary>
    /// <param name="acceleratorScope">The element whose keyboard shortcuts include Alt+Up.</param>
    /// <param name="results">The gallery's header: its Recursive box, folder chips and Select all.</param>
    /// <param name="scopeChanged">Called after the listed folder or archive changes.</param>
    /// <param name="selectFolderContents">Checks everything in the listed folder.</param>
    /// <param name="openArchive">Opens a container listed beside the folders.</param>
    internal ArchiveFolderNavigation(UIElement acceleratorScope, AssetResultsView results,
        Action scopeChanged, Action selectFolderContents, Action<ArchiveCatalogEntry> openArchive)
    {
        _results = results;
        _scopeChanged = scopeChanged;
        _selectFolderContents = selectFolderContents;
        _openArchive = openArchive;
        _scope = _root;
        _source = new FolderSource(this);
        _tree.AcceleratorScope = acceleratorScope;
        _tree.SelectionChanged += OnTreeSelectionChanged;
        _tree.UpRequested += OnTreeUpRequested;
        _location.Up.Click += OnUpClicked;
        AutomationProperties.SetAutomationId(_location.Up, "Browser.Up");
        AutomationProperties.SetAutomationId(_location.Path, "Browser.Location");
        _results.Recursive.IsChecked = true;
        _results.Recursive.Checked += OnIncludeSubfoldersChanged;
        _results.Recursive.Unchecked += OnIncludeSubfoldersChanged;
        _results.SelectFolder.Click += OnSelectFolderContents;
        AutomationProperties.SetAutomationId(_results.Recursive, "Browser.IncludeSubfolders");
        AutomationProperties.SetAutomationId(_results.SelectFolder, "Browser.SelectFolderContents");
    }

    /// <summary>The folder tree, for the layout's tree pane.</summary>
    internal AssetTreePane Tree => _tree;

    /// <summary>Up and the steps from the source's root to the listed place, for the layout's location bar.</summary>
    internal AssetLocationBar Location => _location;

    internal string CurrentScope => _archive?.ExportPath ?? _scope.Path.TrimEnd('/');

    /// <summary>A node's records and subfolders, for the source's check owner.</summary>
    internal static IEnumerable<object> ChildrenOf(object node) =>
        node is ArchiveFolder folder ? folder.Folders.Cast<object>().Concat(folder.Entries) : [];

    /// <summary>A record's export identity; folders have none.</summary>
    internal static AssetReference? IdentityOf(object node) => (node as ArchiveCatalogEntry)?.Reference;

    internal void Initialize(LocalizationController localization)
    {
        _localization = localization;
        _tree.Initialize(localization, "Archive");
        BindShared(_location.Up, AutomationProperties.NameProperty, "Browser.Up");
        BindShared(_location.Up, ToolTipService.ToolTipProperty, "Browser.Up");
        BindShared(_results.Recursive, ContentControl.ContentProperty, "Browser.IncludeSubfolders");
        BindShared(_results.Recursive, ToolTipService.ToolTipProperty, "Browser.IncludeSubfoldersHelp");
        BindShared(_results.SelectFolder, ContentControl.ContentProperty, "Browser.SelectFolderContents");
        BindShared(_results.SelectFolder, ToolTipService.ToolTipProperty, "Browser.SelectFolderContentsHelp");
        BindShared(_results.FoldersHeading, TextBlock.TextProperty, "Browser.ChildLocations");
        BindShared(_results.Sort, AutomationProperties.NameProperty, "Browser.Sort");
        BindShared(_results.Sort, ToolTipService.ToolTipProperty, "Browser.Sort");
        BindShared(_results.Search, TextBox.PlaceholderTextProperty, "Browser.Search");
        BindShared(_results.Search, AutomationProperties.NameProperty, "Browser.Search");
        localization.Language.Changed += OnLanguageChanged;
        OnLanguageChanged(null, EventArgs.Empty);
    }

    private IStringCatalog SharedCatalog(IStringCatalog catalog) =>
        SharedStrings.Create(catalog.Culture, _localization!.Language.IsPseudoLocalized);

    private void BindShared(DependencyObject target, DependencyProperty property, string key) =>
        _localization!.Bind(target, property, catalog => SharedCatalog(catalog).GetString(key));

    private void OnLanguageChanged(object? sender, EventArgs args)
    {
        if (_localization is null) return;
        var shared = SharedCatalog(_localization.Language.Catalog);
        _results.FilterLabel = shared.GetString("Browser.Filters");
        _results.Shortcuts.SetCaptions(shared);
    }

    internal void SetAssetsActive(bool active)
    {
        _showingAssets = active;
        UpdateFolderPane();
        UpdateLocation();
    }

    internal void SetRootLabel(string label)
    {
        _root.Name = label;
        if (_bound) _tree.Refresh();
        UpdateLocation();
    }

    /// <summary>Gathers a new source's folders from its records (cabinet records by export path) and lists its root.</summary>
    /// <param name="entries">Every record the gallery shows.</param>
    /// <param name="useCabinetPaths">Whether the records are a cabinet's, named by their export paths.</param>
    /// <param name="rootName">The opened folder's or file's name.</param>
    /// <returns>The root folder, for the source's check owner.</returns>
    internal ArchiveFolder Build(IEnumerable<ArchiveCatalogEntry> entries, bool useCabinetPaths, string rootName)
    {
        Unbind();
        _checks = null;
        _entryFolders.Clear();
        _folderSet.Clear();
        _root = new ArchiveFolder(rootName, string.Empty, null);
        _folderSet.Add(_root);
        var folders = new Dictionary<string, ArchiveFolder>(StringComparer.Ordinal) { [string.Empty] = _root };
        foreach (var entry in entries)
        {
            var pathText = useCabinetPaths ? entry.ExportPath : entry.OriginalPath;
            var components = pathText.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
            var path = string.Empty;
            var parent = _root;
            for (var index = 0; index < components.Length - 1; index++)
            {
                path += components[index] + "/";
                if (!folders.TryGetValue(path, out var folder))
                {
                    folder = new ArchiveFolder(components[index], path, parent);
                    folders.Add(path, folder);
                    _folderSet.Add(folder);
                    parent.Folders.Add(folder);
                }
                parent = folder;
            }
            if (_entryFolders.TryAdd(entry, parent)) parent.Entries.Add(entry);
        }
        _scope = _root;
        _archive = null;
        return _root;
    }

    /// <summary>Shows the folders <see cref="Build" /> gathered, with the source's checks.</summary>
    /// <param name="hasSource">Whether a source is open.</param>
    /// <param name="cabinet">The opened cabinet, whose containers open beside the folders, or null.</param>
    /// <param name="checks">The source's check owner over the built folders, or null where the cabinet keeps its own checks.</param>
    internal void SetEntries(bool hasSource, CabinetOmtCatalog? cabinet, AssetCheckSelection<object>? checks)
    {
        _archives = cabinet is null ? [] : _entryFolders.Keys.Where(cabinet.CanOpenContainer).ToArray();
        _checks = checks;
        _hasSource = hasSource;
        if (hasSource)
        {
            _tree.Bind(_source);
            _bound = true;
            _tree.Reveal(_root, unfold: true);
        }
        UpdateFolderPane();
        UpdateLocation();
    }

    private void Unbind()
    {
        if (!_bound) return;
        _bound = false;
        _tree.Unbind();
    }

    internal bool Contains(ArchiveCatalogEntry entry)
    {
        if (!_showingAssets) return true;
        if (_archive is { } archive) return IsArchiveChild(entry, archive);
        if (!_entryFolders.TryGetValue(entry, out var folder)) return false;
        return _results.Recursive.IsChecked == true ? folder.IsWithin(_scope) : ReferenceEquals(folder, _scope);
    }

    internal bool ContainsDescendant(ArchiveCatalogEntry entry) =>
        _entryFolders.TryGetValue(entry, out var folder) && folder.IsWithin(_scope);

    private static bool IsArchiveChild(ArchiveCatalogEntry entry, ArchiveCatalogEntry archive) =>
        entry.Reference.OccurrenceId is not null && entry.Reference.Path.Length > archive.ExportPath.Length &&
        AssetPath.IsWithin(entry.Reference.Path, archive.ExportPath, StringComparer.Ordinal);

    internal void ShowArchive(ArchiveCatalogEntry archive)
    {
        _archive = archive;
        UpdateLocation();
        _scopeChanged();
    }

    private void OnTreeSelectionChanged(object? sender, AssetTreeEventArgs args)
    {
        if (args.Node is ArchiveFolder folder) OpenFolder(folder, reveal: false);
    }

    private void OnTreeUpRequested(object? sender, AssetTreeEventArgs args) => args.Handled = GoUp();

    private void OnUpClicked(object sender, RoutedEventArgs args) => GoUp();

    /// <summary>Leaves an opened archive for its folder, or lists the parent folder.</summary>
    /// <returns>False at the root.</returns>
    private bool GoUp()
    {
        if (!_showingAssets || !_hasSource) return false;
        if (_archive is not null)
        {
            _archive = null;
            UpdateLocation();
            _scopeChanged();
            return true;
        }
        if (_scope.Parent is not { } parent) return false;
        OpenFolder(parent, reveal: true);
        return true;
    }

    /// <summary>Lists a folder; an opened archive closes.</summary>
    /// <param name="folder">A folder of the current source.</param>
    /// <param name="reveal">Whether the tree selects the folder's row too, as for a breadcrumb or chip.</param>
    private void OpenFolder(ArchiveFolder folder, bool reveal)
    {
        if (!_showingAssets || !_hasSource || !_folderSet.Contains(folder)) return;
        var changed = _archive is not null || !ReferenceEquals(folder, _scope);
        _archive = null;
        _scope = folder;
        if (reveal && _bound) _tree.Reveal(folder);
        UpdateLocation();
        if (changed) _scopeChanged();
    }

    private void UpdateLocation()
    {
        var available = _showingAssets && _hasSource;
        var steps = new List<object>();
        if (available)
        {
            for (var step = _scope; step is not null; step = step.Parent) steps.Insert(0, step);
            if (_archive is { } archive) steps.Add(archive);
        }
        _location.Show<object>(steps, LocationLabel, OpenLocation);
        _location.Up.IsEnabled = available && (_archive is not null || _scope.Parent is not null);
        if (_bound)
        {
            _tree.ContainerExitName = _archive is null ? null : _scope.Name;
            _tree.RefreshCommands();
        }
        _results.Recursive.Visibility = available && _archive is null && _scope.Folders.Count != 0
            ? Visibility.Visible : Visibility.Collapsed;
        _results.SelectFolder.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
        var children = available && _archive is null
            ? _scope.Folders.Cast<object>().Concat(_archives.Where(entry =>
                    _entryFolders.TryGetValue(entry, out var folder) && ReferenceEquals(folder, _scope)))
                .OrderBy(LocationLabel, StringComparer.OrdinalIgnoreCase).ToArray()
            : [];
        _results.Shortcuts.Show(children, LocationLabel, OpenLocation, isContainer: static location => location is ArchiveCatalogEntry);
    }

    private static string LocationLabel(object location) => location switch
    {
        ArchiveFolder folder => folder.Name,
        ArchiveCatalogEntry entry => Path.GetFileName(entry.ExportPath),
        _ => string.Empty
    };

    private void OpenLocation(object location)
    {
        if (location is ArchiveFolder folder) OpenFolder(folder, reveal: true);
        else if (location is ArchiveCatalogEntry archive && !ReferenceEquals(archive, _archive)) _openArchive(archive);
    }

    private void OnSelectFolderContents(object sender, RoutedEventArgs args)
    {
        if (_showingAssets && _hasSource) _selectFolderContents();
    }

    private void OnIncludeSubfoldersChanged(object sender, RoutedEventArgs args) => _scopeChanged();

    private void UpdateFolderPane() => _tree.IsEnabled = _showingAssets && _hasSource;

    public void Dispose()
    {
        _tree.SelectionChanged -= OnTreeSelectionChanged;
        _tree.UpRequested -= OnTreeUpRequested;
        _tree.AcceleratorScope = null;
        Unbind();
        _location.Up.Click -= OnUpClicked;
        _results.Recursive.Checked -= OnIncludeSubfoldersChanged;
        _results.Recursive.Unchecked -= OnIncludeSubfoldersChanged;
        _results.SelectFolder.Click -= OnSelectFolderContents;
        if (_localization is not null) _localization.Language.Changed -= OnLanguageChanged;
        _results.Shortcuts.Show<object>([], LocationLabel, OpenLocation);
        _entryFolders.Clear();
        _folderSet.Clear();
        _archives = [];
        _archive = null;
        _checks = null;
    }

    /// <summary>The Files tree as the shared pane reads it: folders are the levels; files stay in the gallery.</summary>
    private sealed class FolderSource(ArchiveFolderNavigation owner) : IBrowserTreeSource<object>
    {
        public object Root => owner._root;
        public bool StartsExpanded => true;
        public string SourceLabel => owner._root.Name;
        public int FileCount => owner._entryFolders.Count;
        public int ShownFileCount => owner._entryFolders.Count;
        public AssetCheckSelection<object>? Checks => owner._checks;
        public object? ListedLevel => owner._scope;

        public bool Contains(object node) => node is ArchiveFolder folder
            ? owner._folderSet.Contains(folder)
            : node is ArchiveCatalogEntry entry && owner._entryFolders.ContainsKey(entry);

        public IReadOnlyList<object> Children(object node) => node is ArchiveFolder folder ? folder.Folders : [];
        public bool HasChildren(object node) => node is ArchiveFolder { Folders.Count: > 0 };

        public object? Parent(object node) => node switch
        {
            ArchiveFolder folder => folder.Parent,
            ArchiveCatalogEntry entry => owner._entryFolders.GetValueOrDefault(entry),
            _ => null
        };

        public string Name(object node) => node switch
        {
            ArchiveFolder folder => folder.Name,
            ArchiveCatalogEntry entry => Path.GetFileName(entry.OriginalPath),
            _ => string.Empty
        };

        public string? Glyph(object node) => node is ArchiveFolder ? FolderGlyph : null;
        public bool IsLevel(object node) => node is ArchiveFolder;
        public bool CanCheck(object node) => owner._checks is not null;
        public bool CanOpen(object node) => false;
    }
}
