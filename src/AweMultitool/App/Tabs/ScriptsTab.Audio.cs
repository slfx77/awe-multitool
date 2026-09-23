using AweMultitool.Core.Formats.Script;
using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Operations;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.WinUI.Playback;
using BindingStatus = AweMultitool.Core.Formats.Script.DialogueAudioStatus;

namespace AweMultitool;

/// <summary>Adapts uniquely resolved dialogue rows to shared native playback and source ownership.</summary>
public sealed partial class ScriptsTab
{
    private readonly Dictionary<string, DialogueAudioReport> _dialogueReports = new(StringComparer.Ordinal);
    private readonly NativeMediaSession _dialogueMedia;
    private readonly List<Task> _dialoguePending = [];
    private BrowserSnapshot? _dialogueRowsSnapshot;
    private CancellationToken _dialogueSourceCancellation;
    private CancellationTokenRegistration _dialogueRetired;
    private CancellationTokenSource? _dialogueWork;
    private Task? _dialogueDisposal;
    private int _dialogueVersion;

    /// <summary>Retires old voice identities even while the retained Scripts pane is hidden.</summary>
    /// <param name="cancellationToken">The source snapshot's lifetime, retained through playback.</param>
    private void BeginDialogueSource(CancellationToken cancellationToken)
    {
        _dialogueRetired.Dispose();
        _dialogueRowsSnapshot = null;
        _scriptPresentation = null;
        DetailsPane.Clear();
        ResetDialogueAudio();
        _dialogueReports.Clear();
        _dialogueSourceCancellation = cancellationToken;
        _dialogueRetired = cancellationToken.Register(() => DispatcherQueue.TryEnqueue(() =>
        {
            if (_disposed || !cancellationToken.IsCancellationRequested || cancellationToken != _dialogueSourceCancellation) return;
            _scriptPresentation = null;
            DetailsPane.Clear();
            ResetDialogueAudio();
        }));
    }

    /// <summary>Cancels row resolution and detaches the player before publishing new details.</summary>
    private void ResetDialogueAudio()
    {
        _dialogueVersion++;
        _dialogueWork?.Cancel();
        _dialogueWork = null;
        TrackDialogue(RetireDialogueAsync());
        DialoguePlayback.Visibility = Visibility.Collapsed;
        DialogueAudioSection.Visibility = Visibility.Collapsed;
        UiText.SetValue(DialogueAudioStatus, TextBlock.TextProperty, "");
        DialogueAudioPath.Text = "";
    }

    /// <summary>Resolves a row and prepares a verified source without automatically starting its voice.</summary>
    /// <param name="line">The authored row selected in the current dialogue table.</param>
    private async Task ShowDialogueAudioAsync(ScriptLineRow line)
    {
        if (_disposed || _dialogueRowsSnapshot is not { } snapshot ||
            _currentTable is not { Table.Kind: ScriptTableKind.Dialogue } table || line.Line.Index == 0) return;
        var version = _dialogueVersion;
        using var work = CancellationTokenSource.CreateLinkedTokenSource(_dialogueSourceCancellation);
        _dialogueWork = work;
        var token = work.Token;
        DialogueAudioSection.Visibility = Visibility.Visible;
        UiText.Bind(DialogueAudioStatus, TextBlock.TextProperty, "Dialogue.AudioResolving");
        try
        {
            await using var lease = _folder?.AcquireCurrent();
            if (lease is null || !ReferenceEquals(lease.Snapshot, snapshot) || !IsDialogueCurrent(version, snapshot)) return;
            if (!_dialogueReports.TryGetValue(table.Path, out var report))
            {
                report = await Task.Run(() => DialogueAudioResolver.Load(table.Path, token), token);
                token.ThrowIfCancellationRequested();
                if (!IsDialogueCurrent(version, snapshot)) return;
                if (report.TableSha256 != table.Sha256)
                {
                    UiText.Bind(DialogueAudioStatus, TextBlock.TextProperty, "Dialogue.AudioTableChanged");
                    return;
                }
                _dialogueReports[table.Path] = report;
            }
            if (!IsDialogueCurrent(version, snapshot) || token.IsCancellationRequested) return;
            var binding = report.Rows.Single(row => row.LineIndex == line.Line.Index);
            UiText.Bind(DialogueAudioStatus, TextBlock.TextProperty, binding.Status switch
            {
                BindingStatus.Matched => "Dialogue.AudioMatched",
                BindingStatus.Missing => "Dialogue.AudioMissing",
                BindingStatus.Ambiguous => "Dialogue.AudioAmbiguous",
                _ => "Dialogue.AudioUnsupported"
            });
            DialogueAudioPath.Text = binding.ExpectedPath ?? "";
            if (binding.Status != BindingStatus.Matched) return;
            DialoguePlayback.Visibility = Visibility.Visible;
            var candidate = binding.Candidates.Single();
            await _dialogueMedia.ReplaceAsync(
                preparationToken => PrepareDialogueAsync(candidate, snapshot, version, preparationToken),
                autoPlay: false, cancellationToken: snapshot.CancellationToken);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested || _disposed || version != _dialogueVersion)
        {
            // A retired row cannot overwrite the current row's binding or resume its voice.
        }
        catch (Exception ex)
        {
            if (!_disposed && version == _dialogueVersion)
                UiText.SetValue(DialogueAudioStatus, TextBlock.TextProperty, ex.Message);
        }
        finally
        {
            if (ReferenceEquals(_dialogueWork, work)) _dialogueWork = null;
        }
    }

    /// <summary>Checks both row identity and the window's source generation before publishing asynchronous results.</summary>
    /// <param name="version">The row revision captured before reading.</param>
    /// <param name="snapshot">The source generation whose bytes and companions were resolved.</param>
    /// <returns>True only while this row and source still own the visible details.</returns>
    private bool IsDialogueCurrent(int version, BrowserSnapshot snapshot)
        => !_disposed && version == _dialogueVersion && ReferenceEquals(snapshot, _dialogueRowsSnapshot) &&
           _folder?.IsCurrent(snapshot) == true;

    /// <summary>Transfers a source lease and verified file to native playback with an independent bounded waveform cursor.</summary>
    /// <param name="candidate">The single voice identity and hash accepted by the game-specific resolver.</param>
    /// <param name="snapshot">The source whose table selected this voice.</param>
    /// <param name="version">The selected row revision.</param>
    /// <param name="cancellationToken">Shared preparation cancellation, including source retirement.</param>
    /// <returns>Native input owning its temporary file and source lease.</returns>
    /// <exception cref="OperationCanceledException">The source or selected row was replaced.</exception>
    private async Task<PreparedMediaInput> PrepareDialogueAsync(DialogueAudioCandidate candidate,
        BrowserSnapshot snapshot, int version, CancellationToken cancellationToken)
    {
        var lease = _folder?.AcquireCurrent();
        DialogueAudioResult? prepared = null;
        try
        {
            if (lease is null || !ReferenceEquals(lease.Snapshot, snapshot) || !IsDialogueCurrent(version, snapshot))
                throw new OperationCanceledException("The dialogue source or row was replaced.", cancellationToken);
            prepared = await AweOperations.PrepareDialogueAudioAsync(new(candidate), cancellationToken);
            var waveform = await WavePcmSourceAdapter.TryCreateFileFactoryAsync(prepared.FilePath, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsDialogueCurrent(version, snapshot))
                throw new OperationCanceledException("The dialogue source or row was replaced.", cancellationToken);
            var input = PreparedMediaInput.FromFile(prepared.FilePath, prepared, lease);
            if (waveform is not null)
                input.WithWaveformSource(waveform, WavePcmSourceAdapter.CreateCacheRequest(prepared.FilePath));
            prepared = null;
            lease = null;
            return input;
        }
        finally
        {
            try { if (prepared is not null) await prepared.DisposeAsync(); }
            finally { if (lease is not null) await lease.DisposeAsync(); }
        }
    }

    /// <summary>Retains already-observed operational work until window teardown drains its ownership.</summary>
    /// <param name="task">A resolution or cleanup task that handles its own operational failures.</param>
    private void TrackDialogue(Task task)
    {
        _dialoguePending.RemoveAll(item => item.IsCompleted);
        _dialoguePending.Add(task);
    }

    /// <summary>Detaches obsolete playback immediately and reports cleanup failures without changing a newer row.</summary>
    private async Task RetireDialogueAsync()
    {
        try { await _dialogueMedia.ClearAsync(); }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning("Dialogue preview cleanup failed: {0}", ex);
        }
    }

    /// <summary>Surfaces a current native player's failure beside its unchanged resolved source identity.</summary>
    /// <param name="sender">The shared owner that rejected a stale player's notification.</param>
    /// <param name="message">The native failure message, or the shared localized fallback.</param>
    private void DialogueFailed(object? sender, string message)
    {
        if (!_disposed) UiText.SetValue(DialogueAudioStatus, TextBlock.TextProperty, message);
    }

    /// <summary>Detaches panel layout and attempts every subscription and player cleanup before reporting collected failures.</summary>
    /// <returns>Completion after owned reads and playback retire; accumulated cleanup failures are reported together.</returns>
    /// <exception cref="AggregateException">One or more cleanup operations failed after the remaining owners were visited.</exception>
    private async Task DisposeDialogueAudioAsync()
    {
        _disposed = true;
        _dialogueVersion++;
        Loaded -= OnLoaded;
        _dialogueMedia.Failed -= DialogueFailed;
        List<Exception> failures = [];
        try { UnregisterPropertyChangedCallback(VisibilityProperty, _detailsVisibilityToken); }
        catch (Exception ex) { failures.Add(ex); }
        FileSearchToolbar.SearchChanged -= FileSearch_Changed;
        _fileTypes.Changed -= FileTypes_Changed;
        FilterBox.SearchChanged -= Filter_SearchChanged;
        try { FileTypeFilters.Dispose(); }
        catch (Exception ex) { failures.Add(ex); }
        try { _fileFilter.Dispose(); }
        catch (Exception ex) { failures.Add(ex); }
        try { await FileSearchToolbar.DisposeAsync(); }
        catch (Exception ex) { failures.Add(ex); }
        try { await FilterBox.DisposeAsync(); }
        catch (Exception ex) { failures.Add(ex); }
        _selectedFile = null;
        _selectedItem = null;
        _files = [];
        try { _itemFilter.Dispose(); }
        catch (Exception ex) { failures.Add(ex); }
        try { _panelClamp?.Dispose(); }
        catch (Exception ex) { failures.Add(ex); }
        try { FilesPanel.Dispose(); }
        catch (Exception ex) { failures.Add(ex); }
        try { ItemsPanel.Dispose(); }
        catch (Exception ex) { failures.Add(ex); }
        try { DetailsPane.Dispose(); }
        catch (Exception ex) { failures.Add(ex); }
        try { await _dialogueRetired.DisposeAsync(); }
        catch (Exception ex) { failures.Add(ex); }
        try { _folder?.Dispose(); }
        catch (Exception ex) { failures.Add(ex); }
        try { await _scriptsLifetime.CancelAsync(); }
        catch (Exception ex) { failures.Add(ex); }
        try { if (_dialogueWork is { } work) await work.CancelAsync(); }
        catch (Exception ex) { failures.Add(ex); }
        try { await _dialogueMedia.DisposeAsync(); }
        catch (Exception ex) { failures.Add(ex); }
        try { await Task.WhenAll(_dialoguePending); }
        catch (OperationCanceledException)
        {
            // Pane lifetime cancellation is expected while an owned source scan drains.
        }
        catch (Exception ex) { failures.Add(ex); }
        try { _scriptsLifetime.Dispose(); }
        catch (Exception ex) { failures.Add(ex); }
        try { DialoguePlayback.Dispose(); }
        catch (Exception ex) { failures.Add(ex); }
        if (failures.Count > 0) throw new AggregateException("Dialogue preview teardown failed.", failures);
    }
}
