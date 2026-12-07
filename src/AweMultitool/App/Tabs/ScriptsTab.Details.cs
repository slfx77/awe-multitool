using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Presentation.Scripts;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Inspection;

namespace AweMultitool;

/// <summary>Adapts existing script selections and navigation to retained shared native details.</summary>
public sealed partial class ScriptsTab
{
    private ScriptsPresentation? _scriptPresentation;
    private Gen4TextPresentation? _textPresentation;

    /// <summary>Retires the previous dialogue, shared document and object record before changing the selected source row.</summary>
    private void ResetDetails()
    {
        ResetDialogueAudio();
        DetailsPane.Clear();
        _objectRecord.Clear();
    }

    /// <summary>Restores the selected file's summary after deliberate item deselection or reference navigation.</summary>
    private void ShowCurrentFileDetails()
    {
        if (_currentTable is { } table) ShowTableDetails(table);
        else if (_currentLevel is { } level) ShowLevelDetails(level);
        else if (_currentText is { } text) ShowGen4FileDetails(text);
        else ResetDetails();
    }

    /// <summary>Shows retained definition resolution or script metadata through the shared property and text control.</summary>
    /// <param name="row">The exact current file occurrence, independent of file visibility filters.</param>
    private void ShowGen4FileDetails(Gen4TextFileRow row)
    {
        ResetDetails();
        if (_textPresentation is { } presentation) ShowDocument(presentation.File(row.Source));
    }

    /// <summary>Shows one original property or parsed script row without invoking dialogue audio resolution.</summary>
    /// <param name="row">The item and its original file/index identity retained through filtering.</param>
    private void ShowGen4ItemDetails(Gen4TextItemRow row)
    {
        ResetDetails();
        if (_textPresentation is { } presentation && ReferenceEquals(_currentText?.Source, row.Source))
            ShowDocument(presentation.Item(row.Source, row.Index));
    }

    /// <summary>Shows the original level's counts and wiring guidance through the shared document control.</summary>
    /// <param name="entry">The exact accepted catalog level.</param>
    private void ShowLevelDetails(GamScriptLevel entry)
    {
        ResetDetails();
        if (_scriptPresentation is { } presentation) ShowDocument(presentation.Level(entry));
    }

    /// <summary>Shows authored object properties and existing resolved or unresolved script links as a record.</summary>
    /// <param name="row">The original object row, whose index survives filtering.</param>
    /// <remarks>The shared details view takes the same document whenever the record cannot be shown.</remarks>
    private void ShowObjectDetails(ScriptObjectRow row)
    {
        ResetDetails();
        if (_scriptPresentation is not { } presentation || _currentLevel is not { } level) return;
        var document = presentation.Object(level, row.Index);
        if (_disposed || _dialogueRowsSnapshot is not { } snapshot ||
            _folder?.IsCurrent(snapshot) != true || snapshot.CancellationToken.IsCancellationRequested) return;
        if (!_objectRecord.TryShow(document, snapshot.CancellationToken)) ShowDocument(document);
    }

    /// <summary>Shows exact decoded table text and original metadata without reparsing or reformatting source data.</summary>
    /// <param name="row">The selected original table row.</param>
    private void ShowTableDetails(ScriptTableRow row)
    {
        ResetDetails();
        if (_scriptPresentation is { } presentation) ShowDocument(presentation.Table(row.Table));
    }

    /// <summary>Shows original line fields while retaining the existing verified dialogue preparation workflow.</summary>
    /// <param name="row">The selected authored line.</param>
    private void ShowLineDetails(ScriptLineRow row)
    {
        ResetDetails();
        if (_scriptPresentation is not { } presentation || _currentTable is not { } table) return;
        ShowDocument(presentation.Line(table.Table, row.Line));
        _dialogueTrace?.Record("initial-document");
        TrackDialogue(ShowDialogueAudioAsync(row));
    }

    /// <summary>Binds immutable details only while their exact accepted browser source remains current.</summary>
    /// <param name="document">A document belonging to the accepted source and catalog mapping.</param>
    /// <param name="preserveView">Whether a same-row metadata refresh retains the existing native workflow and view state.</param>
    private void ShowDocument(StructuredDocument document, bool preserveView = false)
    {
        if (_disposed || _dialogueRowsSnapshot is not { } snapshot ||
            _folder?.IsCurrent(snapshot) != true || snapshot.CancellationToken.IsCancellationRequested) return;
        DetailsPane.SetDocument(document, preserveView, NavigateDocumentReference, snapshot.CancellationToken);
    }

    /// <summary>Rejects retired references before recording the exact return location in Shared's bounded history.</summary>
    /// <param name="target">The exact shared reference occurrence activated by the user.</param>
    private void NavigateDocumentReference(InspectionTarget target)
    {
        if (_disposed || _dialogueRowsSnapshot is not { } snapshot ||
            _folder?.IsCurrent(snapshot) != true || snapshot.CancellationToken.IsCancellationRequested ||
            _scriptPresentation is not { } presentation || _currentLevel is not { } currentLevel) return;
        var currentIndex = _selectedItem is ScriptObjectRow current ? current.Index : -1;
        var currentTarget = presentation.LevelTarget(currentLevel, currentIndex);
        if (!_referenceNavigation.TryNavigateFrom(currentTarget, target, out var level, out var index) || level is null) return;
        BackButton.IsEnabled = _referenceNavigation.CanGoBack;
        JumpTo(level, index);
    }
}
