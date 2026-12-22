using AweMultitool.Core.Browsing;
using AweMultitool.Core.Presentation.Dialogue;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Dialogue;
using Slfx77.Multitool.Core.Dialogue.Browse;
using Slfx77.Multitool.Core.Dialogue.Lines;
using Slfx77.Multitool.Core.Records;
using Slfx77.Multitool.WinUI.Dialogue;
using Slfx77.Multitool.WinUI.Records;

namespace AweMultitool;

/// <summary>Connects the source's conversation data to the retained Shared Browse, Lines and speech controls.</summary>
internal sealed class DialogueTabAdapter : IAsyncDisposable
{
    private readonly WindowWorkflowContext _context;
    private readonly ComboBox _browseBy = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _title = new() { FontSize = 20, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _sourcePath = new() { TextWrapping = TextWrapping.Wrap };
    private readonly RecordView _fields = new();
    private readonly StackPanel _voiceAndDetails;
    private readonly DialogueVoiceController _voice;
    private BrowserSnapshot? _snapshot;
    private AweDialogueCatalog? _catalog;
    private ConversationIndex? _index;
    private ConversationLine? _line;
    private bool _active;

    internal DialogueTabAdapter(WindowWorkflowContext context)
    {
        _context = context;
        _voice = new DialogueVoiceController(context);
        var localization = context.Window.Localization;
        View.Initialize(localization);
        // The line gets the room: the pane beside it lists the conditions and plays the recording, and no table has outcomes.
        View.HideColumns(ConversationLinesColumns.WhenId, ConversationLinesColumns.ThenId, ConversationLinesColumns.VoiceId);
        _fields.Initialize(localization);
        _voiceAndDetails = new StackPanel { Spacing = 8, Children = { _voice.View, _fields } };
        View.ConversationHeader = new StackPanel { Spacing = 4, Children = { _title, _sourcePath } };
        View.BrowseCommands = _browseBy;
        AutomationProperties.SetAutomationId(_browseBy, "AWE.Dialogue.BrowseBy");
        localization.Bind(_browseBy, AutomationProperties.NameProperty, "Data.Dialogue.BrowseBy");
        foreach (var key in new[] { "Data.Dialogue.Table", "Data.Dialogue.Speaker" })
        {
            var item = new ComboBoxItem();
            localization.BindChoice(item, key);
            _browseBy.Items.Add(item);
        }
        _browseBy.SelectedIndex = 0;
        _browseBy.SelectionChanged += OnModeChanged;
        View.BrowseSelectionChanged += OnTopicChanged;
        View.LineSelectionChanged += OnLineChanged;
    }

    internal DialogueWorkspace View { get; } = new();

    internal async Task ShowAsync(BrowserSnapshot snapshot, string path, ScriptBrowserCatalogResult catalog, CancellationToken token)
    {
        var text = _context.Window.Localization.Language.Catalog;
        var labels = new AweDialogueLabels(text.GetString("Data.Dialogue.Table"), text.GetString("Data.Dialogue.Scene"),
            text.GetString("Data.Dialogue.Speaker"), text.GetString("Data.Dialogue.Fields"),
            text.GetString("Data.Dialogue.Unnamed"));
        var title = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        if (string.IsNullOrEmpty(title)) title = path;
        var kind = snapshot.Source is IArchiveAssetSource ? ConversationSourceKind.Archive : ConversationSourceKind.Folder;
        var projected = await Task.Run(() => AweDialogueCatalog.Build(path, title,
            catalog.Tables.Concat(catalog.PlainTextDialogue), labels, token, kind), token);
        token.ThrowIfCancellationRequested();
        if (!_context.Workspace.Session.IsCurrent(snapshot)) return;

        _snapshot = snapshot;
        _catalog = projected;
        _index = ConversationIndex.Create(projected.Document);
        RebuildBrowse();
    }

    internal void SetPresentationActive(bool active)
    {
        if (_active == active) return;
        _active = active;
        RefreshVoice();
    }

    internal async Task ClearAsync()
    {
        _snapshot = null;
        _catalog = null;
        _index = null;
        View.SetBrowseSource(null);
        ShowTopic(null, null);
        await _voice.ResetSourceAsync();
    }

    public async ValueTask DisposeAsync()
    {
        _browseBy.SelectionChanged -= OnModeChanged;
        View.BrowseSelectionChanged -= OnTopicChanged;
        View.LineSelectionChanged -= OnLineChanged;
        await ClearAsync();
        View.Dispose();
        await _voice.DisposeAsync();
    }

    private void OnModeChanged(object sender, SelectionChangedEventArgs args) => RebuildBrowse();

    private void RebuildBrowse()
    {
        if (_index is not { } index) return;

        var text = _context.Window.Localization.Language.Catalog;
        var root = _browseBy.SelectedIndex == 1
            ? ConversationSpeakerTree.BySpeaker(index, ConversationSpeakerLevel.Anchor, false, text)
            : ConversationBrowseTree.ByScript(index, text);
        View.SetBrowseSource(new ConversationBrowseSource(root, index, index.Document.Source.Label,
            startsExpanded: true, showIds: false, strings: text));
        ShowTopic(null, null);
    }

    private void OnTopicChanged(object? sender, ConversationBrowseNode? node) =>
        ShowTopic(node is { Kind: ConversationBrowseNodeKind.Topic, Key: { } key } ? _index?.Topic(key) : null,
            node?.Scope);

    private void ShowTopic(ConversationTopic? topic, ConversationKey? scope)
    {
        _line = null;
        _title.Text = topic?.Name ?? "";
        _sourcePath.Text = topic?.Lines.FirstOrDefault()?.Origin?.Path ?? "";
        _fields.Show(null);
        View.SetLines(topic is not null && _index is { } index
            ? new ConversationLinesRows(index, [topic.Key], scope, _context.Window.Localization.Language.Catalog)
            : null);
        var voices = topic is not null && topic.Lines.Any(line => _catalog?.FindSource(line.Key)?.SupportsVoice == true);
        _voice.View.Visibility = voices ? Visibility.Visible : Visibility.Collapsed;
        View.HasVoices = voices;
        View.SpeechContent = topic is null ? null : _voiceAndDetails;
        RefreshVoice();
    }

    private void OnLineChanged(object? sender, ConversationLinesRow? selected)
    {
        _line = selected?.Line;
        _fields.Show(_line is { } line ? new RecordDocument("", null, line.Sections) : null);
        RefreshVoice();
    }

    private void RefreshVoice() => _voice.Select(_active ? _snapshot : null,
        _active && _line is { } selected ? _catalog?.FindSource(selected.Key) : null);
}
