using System.Globalization;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Scene;
using AweMultitool.Core.Presentation.Levels;
using AweMultitool.Core.Presentation.Maps;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Presentation;
using Slfx77.Multitool.Core.Worlds;
using Slfx77.Multitool.WinUI.Direct3D12;
using Slfx77.Multitool.WinUI.Documents;
using Slfx77.Multitool.WinUI.Presentation;
using Slfx77.Multitool.WinUI.Worlds;

namespace AweMultitool;

/// <summary>Mounts the Shared Maps host on the window's retained folder and native graphics owners.</summary>
internal sealed class AweWorldCatalogPane : IAsyncDisposable, IWorldViewerPanelProvider
{
    private readonly WorldViewerHost _host = new();
    private readonly Grid _view = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock _title = new() { FontSize = 22, TextWrapping = TextWrapping.Wrap };
    private readonly Grid _heading = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(4, 4, 4, 8) };
    private readonly Border _platformBadge;
    private readonly StructuredDetailsView _sourceDetails = new();
    private readonly LevelLayerSelection _levelLayers = new();
    private readonly LayerSelectionControl _levelLayerControl = new() { LayerAutomationIdPrefix = "Maps.Level.Layers." };
    private readonly ComboBox _story = new();
    private readonly CheckBox _sceneBackground = new() { IsChecked = true };
    private readonly ComboBox _sceneDepth = new();
    private readonly LayerSelection _sceneBodies = new();
    private readonly LayerSelectionControl _sceneBodyControl = new();
    private readonly StackPanel _sceneSettings = new() { Spacing = 8 };
    private readonly CheckBox _walkGridMarkers = new() { IsChecked = true };
    private readonly StackPanel _levelSettings = new() { Spacing = 8 };
    private readonly SharedFolderBinding _folder;
    private readonly WindowWorkflowContext _context;
    private readonly AweWorldMapExportPanel _mapExport;
    private readonly AweWorldChapterPane _chapters;
    private AweWorldSource? _source;
    private CancellationTokenSource? _storyRead;
    private Task? _storyTask;
    private Task? _retirement;
    private bool _settingStory;
    private bool _settingScene;
    private WorldEntry? _bodyEntry;

    internal AweWorldCatalogPane(WindowWorkflowContext context)
    {
        _context = context;
        _mapExport = new AweWorldMapExportPanel(context) { SceneOptions = SceneOptions };
        _chapters = new AweWorldChapterPane(context, (entry, token) => _host.SelectEntryAsync(entry.Id, cancellationToken: token));
        var localization = context.Window.Localization;
        var platform = new TextBlock();
        AutomationProperties.SetAutomationId(platform, "Maps.GamePlatform");
        AutomationProperties.SetAutomationId(_title, "Maps.GameTitle");
        localization.Bind(platform, TextBlock.TextProperty, "Maps.GamePlatform.PC");
        _platformBadge = new Border
        {
            Child = platform, CornerRadius = new CornerRadius(8), VerticalAlignment = VerticalAlignment.Center,
            Background = Application.Current.Resources["ControlFillColorSecondaryBrush"] as Brush,
            Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(8, 0, 0, 0)
        };
        _heading.ColumnDefinitions.Add(new ColumnDefinition());
        _heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _heading.Children.Add(_title);
        Grid.SetColumn(_platformBadge, 1);
        _heading.Children.Add(_platformBadge);
        Grid.SetColumn(_chapters.View, 2);
        _heading.Children.Add(_chapters.View);
        _view.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _view.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _view.Children.Add(_heading);
        Grid.SetRow(_host, 1);
        _view.Children.Add(_host);
        AutomationProperties.SetAutomationId(_sourceDetails, "Maps.Level.SourceDetails");
        _levelLayerControl.Initialize(_levelLayers.Selection, localization, "Levels.Layers");
        _levelLayerControl.UserSelectionChanged += OnLevelLayersChanged;
        _levelSettings.Children.Add(_levelLayerControl);
        _levelSettings.Children.Add(_story);
        AutomationProperties.SetAutomationId(_story, "Maps.Level.Story");
        localization.Bind(_story, AutomationProperties.HelpTextProperty, "Gui.LevelsTab.StoryCombo.ToolTip");
        _story.SelectionChanged += OnStoryChanged;
        BindMapToggle(_sceneBackground, "Maps.Scene.Background", "Gui.ScenesTab.BackgroundCheckBox.Content");
        AutomationProperties.SetAutomationId(_sceneDepth, "Maps.Scene.DepthOrder");
        localization.Bind(_sceneDepth, ComboBox.HeaderProperty, "Scenes.DepthOrder");
        localization.Bind(_sceneDepth, AutomationProperties.NameProperty, "Scenes.DepthOrder");
        foreach (var order in new[] { SceneDepthOrder.LargestInFront, SceneDepthOrder.SmallestInFront })
        {
            var choice = new ComboBoxItem { Tag = order };
            localization.BindChoice(choice, $"Scenes.DepthOrder.{order}");
            _sceneDepth.Items.Add(choice);
        }
        _sceneDepth.SelectedIndex = 0;
        _sceneDepth.SelectionChanged += OnSceneDepthChanged;
        _sceneBodyControl.Initialize(_sceneBodies, localization, "Maps.Scene.Bodies");
        _sceneBodyControl.UserSelectionChanged += OnSceneBodiesChanged;
        _sceneSettings.Children.Add(_sceneBackground);
        _sceneSettings.Children.Add(_sceneDepth);
        _sceneSettings.Children.Add(_sceneBodyControl);
        BindMapToggle(_walkGridMarkers, "Maps.WalkGrid.ObjectMarkers", "Gui.Gen4Tab.ObjectMarkersCheckBox.Content");
        _host.EntryChanged += OnEntryChanged;
        _host.Map.DocumentChanged += OnMapChanged;
        _host.SetPanelProvider(this);
        _host.SetPresentationActive(false);
        // Retire even a hidden preview before the binding admits the next folder.
        context.Workspace.Changed += OnSourceChanged;
        _folder = new SharedFolderBinding(context, _view, nameof(WorldViewerHost), static _ => { }, async (folder, _, token) =>
        {
            token.ThrowIfCancellationRequested();
            var snapshot = context.Workspace.Session.Current ?? throw new InvalidOperationException("The Maps source was replaced.");
            var source = new AweWorldSource(snapshot, folder);
            _source = source;
            UpdateSettingsSnapshot();
            await _host.SetSourceAsync(source, token);
            if (!token.IsCancellationRequested && ReferenceEquals(_source, source))
            {
                _chapters.Follow(source);
                _title.Text = source.GameTitle ?? "";
                UpdateHeading();
            }
        });
    }

    internal FrameworkElement View => _view;
    internal bool IsRetired => _folder.IsRetired && _retirement is { IsCompletedSuccessfully: true };
    internal void SetPresentationActive(bool active)
    {
        _host.SetPresentationActive(active);
        _sourceDetails.SetPresentationActive(active);
    }

    internal void SetGraphics(Direct3D12Graphics graphics) => _host.SetScenePresenterFactory(_ =>
        _host.Scene ?? new AweWorldScenePresenter(graphics, _context.Window, ShowSourceRecord));

    public FrameworkElement? GetPanel(WorldViewerPanelSlot slot, WorldViewerMode mode, WorldEntry? entry)
    {
        var content = entry is not null ? _source?.Resolve(entry) : null;
        if (slot == WorldViewerPanelSlot.Export && content is SceneEntry or Gen4LevelEntry) return _mapExport.View;

        return slot == WorldViewerPanelSlot.Settings ? content switch
        {
            LevelEntry => _levelSettings,
            SceneEntry => _sceneSettings,
            Gen4LevelEntry => _walkGridMarkers,
            _ => null
        } : null;
    }

    private void BindMapToggle(CheckBox control, string id, string key)
    {
        AutomationProperties.SetAutomationId(control, id);
        _context.Window.Localization.Bind(control, ContentControl.ContentProperty, key);
        control.Checked += OnMapSettingsChanged;
        control.Unchecked += OnMapSettingsChanged;
    }

    private void OnEntryChanged(object? sender, WorldEntryChangedEventArgs args)
    {
        _storyRead?.Cancel();
        var source = _source;
        _title.Text = source?.GameTitle ?? "";
        UpdateHeading();
        _mapExport.Follow(source, args.Entry is { } open ? source?.Resolve(open) : null);
        var level = args.Entry is { } entry ? source?.Resolve(entry) as LevelEntry : null;
        _levelLayers.SetContext(level?.Kind);
        SetStoryChoices([]);
        ResetSceneOptions();
        UpdateSettingsSnapshot();
        if (source is not null && level is { Scenario: not null })
        {
            _storyTask = UpdateStoryChoicesAsync(source, args.Entry!, level);
        }
    }

    private void ResetSceneOptions()
    {
        _settingScene = true;
        try
        {
            _bodyEntry = null;
            _sceneBodies.ReplaceOptions([]);
            _sceneBackground.IsChecked = true;
            _sceneDepth.SelectedIndex = 0;
        }
        finally { _settingScene = false; }
    }

    private void OnMapChanged(object? sender, EventArgs args)
    {
        if (_host.CurrentEntry is not { } entry || ReferenceEquals(entry, _bodyEntry) ||
            _host.MapPresentation is not { Inspection: SceneMapPresentation scene } map ||
            !ReferenceEquals(map.Entry, entry)) return;

        _bodyEntry = entry;
        _sceneBodies.ReplaceOptions(scene.Bodies.Select(static body =>
        {
            var offset = body.Record.Offset;
            return new LayerSelectionOption(offset.ToString(CultureInfo.InvariantCulture),
                body.Art.Length == 0 ? DocumentText.Resource("Scene.UnnamedLayer") : DocumentText.Raw(body.Art),
                isSelected: true, description: DocumentText.Resource("Scene.LayerMetadata", body.Depth,
                    offset.ToString("X", CultureInfo.InvariantCulture)));
        }));
    }

    private async Task UpdateStoryChoicesAsync(AweWorldSource source, WorldEntry entry, LevelEntry level)
    {
        using var read = new CancellationTokenSource();
        _storyRead = read;
        try
        {
            var gates = await source.ReadStoryGatesAsync(level, read.Token);
            if (!read.IsCancellationRequested && ReferenceEquals(source, _source) && ReferenceEquals(entry, _host.CurrentEntry))
            {
                SetStoryChoices(gates);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception failure)
        {
            System.Diagnostics.Trace.TraceError("Could not read the level's story gates: {0}", failure);
        }
        finally
        {
            if (ReferenceEquals(_storyRead, read)) _storyRead = null;
        }
    }

    private void SetStoryChoices(IReadOnlyList<int> gates)
    {
        _settingStory = true;
        try
        {
            _story.Items.Clear();
            var whole = new ComboBoxItem();
            _context.Window.Localization.BindChoice(whole, "Levels.Story.Whole");
            _story.Items.Add(whole);
            foreach (var gate in gates)
            {
                var item = new ComboBoxItem { Tag = gate };
                _context.Window.Localization.BindChoice(item, "Levels.Story.Progress", gate);
                AutomationProperties.SetAutomationId(item, "Maps.Level.Story." + gate.ToString(CultureInfo.InvariantCulture));
                _story.Items.Add(item);
            }
            _story.SelectedIndex = 0;
            _story.Visibility = gates.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally { _settingStory = false; }
    }

    private void UpdateSettingsSnapshot() => _source?.SetSettings(new AweWorldSettings
    {
        Level = _levelLayers.ApplyTo(new() { StoryProgress = (_story.SelectedItem as ComboBoxItem)?.Tag as int? }),
        Scene = SceneOptions(),
        ObjectMarkers = _walkGridMarkers.IsChecked == true
    });

    private SceneCompositorOptions SceneOptions() => new()
    {
        IncludeBackground = _sceneBackground.IsChecked == true,
        DepthOrder = (_sceneDepth.SelectedItem as ComboBoxItem)?.Tag is SceneDepthOrder order
            ? order : SceneDepthOrder.LargestInFront,
        IncludedBodyOffsets = _sceneBodies.SelectedCount == _sceneBodies.Options.Count ? null
            : _sceneBodies.SelectedIds.Select(id => int.Parse(id, CultureInfo.InvariantCulture)).ToHashSet()
    };

    private async void OnLevelLayersChanged(object? sender, EventArgs args) => await RefreshSettingsAsync();
    private async void OnSceneBodiesChanged(object? sender, EventArgs args) => await RefreshSettingsAsync();
    private async void OnSceneDepthChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!_settingScene) await RefreshSettingsAsync();
    }

    private async void OnMapSettingsChanged(object sender, RoutedEventArgs args)
    {
        if (!_settingScene) await RefreshSettingsAsync();
    }

    private async void OnStoryChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!_settingStory) await RefreshSettingsAsync();
    }

    private async Task RefreshSettingsAsync()
    {
        if (_source is null || _host.CurrentEntry is null) return;
        UpdateSettingsSnapshot();
        try { await _host.RefreshCurrentEntryAsync(); }
        catch (OperationCanceledException) { }
        catch (Exception failure)
        {
            System.Diagnostics.Trace.TraceError("Could not apply the Maps settings: {0}", failure);
        }
    }

    public FrameworkElement? GetInspectionContent(WorldViewerSelectionEventArgs selection)
    {
        if (selection.Target is not null && selection.Mode == WorldViewerMode.Scene3D &&
            _host.Scene is AweWorldScenePresenter scene && scene.TryReadSourceRecord(out var source, out var token))
        {
            ShowSourceRecord(source!, token);
            return _sourceDetails;
        }

        _sourceDetails.Clear();
        return null;
    }

    private void ShowSourceRecord(StructuredDocument document, CancellationToken token) =>
        _sourceDetails.SetDocument(document, sourceCancellation: token);

    private void UpdateHeading()
    {
        _platformBadge.Visibility = _title.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        _heading.Visibility = _platformBadge.Visibility == Visibility.Visible ||
            _chapters.View.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnSourceChanged(object? sender, EventArgs args)
    {
        _source = null;
        _chapters.Follow(null);
        _mapExport.Follow(null, null);
        _title.Text = "";
        _heading.Visibility = Visibility.Collapsed;
        _storyRead?.Cancel();
        _sourceDetails.Clear();
        _host.ClearSource();
    }

    public ValueTask DisposeAsync()
    {
        _context.Workspace.Changed -= OnSourceChanged;
        _host.EntryChanged -= OnEntryChanged;
        _host.Map.DocumentChanged -= OnMapChanged;
        _levelLayerControl.UserSelectionChanged -= OnLevelLayersChanged;
        _sceneBodyControl.UserSelectionChanged -= OnSceneBodiesChanged;
        _sceneDepth.SelectionChanged -= OnSceneDepthChanged;
        _story.SelectionChanged -= OnStoryChanged;
        _sceneBackground.Checked -= OnMapSettingsChanged;
        _sceneBackground.Unchecked -= OnMapSettingsChanged;
        _walkGridMarkers.Checked -= OnMapSettingsChanged;
        _walkGridMarkers.Unchecked -= OnMapSettingsChanged;
        _storyRead?.Cancel();
        if (_retirement is not { IsCompletedSuccessfully: true })
        {
            _retirement = RetireAsync();
        }
        return new ValueTask(_retirement);
    }

    private async Task RetireAsync()
    {
        await Task.WhenAll(_folder.DisposeAsync().AsTask(), _host.DisposeAsync().AsTask(),
            _mapExport.DisposeAsync().AsTask(), _chapters.DisposeAsync().AsTask(), _storyTask ?? Task.CompletedTask);
        _levelLayerControl.Dispose();
        _sceneBodyControl.Dispose();
        _sourceDetails.Dispose();
    }
}
