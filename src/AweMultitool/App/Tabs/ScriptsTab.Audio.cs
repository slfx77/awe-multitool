using System.Globalization;
using AweMultitool.Core.Formats.Script;
using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Lifetime;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Playback;
using Slfx77.Multitool.WinUI.Playback;
using BindingStatus = AweMultitool.Core.Formats.Script.DialogueAudioStatus;

namespace AweMultitool;

/// <summary>Adapts uniquely resolved dialogue rows to shared native playback and source ownership.</summary>
public sealed partial class ScriptsTab
{
    private readonly Dictionary<string, DialogueAudioReport> _dialogueReports = new(StringComparer.Ordinal);
    private readonly List<Task> _dialoguePending = [];
    private readonly RetainedAsyncDisposal _dialogueInputs = new();
    private Task _dialogueInputRetirement = Task.CompletedTask;
    private readonly MediaWaveformCacheOptions? _waveformCacheOptions = MediaWaveformCacheOptions.ForApplication("AweMultitool");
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
        RetireScriptExports();
        _dialogueRowsSnapshot = null;
        _scriptPresentation = null;
        _textPresentation = null;
        DetailsPane.Clear();
        _objectRecord.Clear();
        ResetDialogueAudio();
        _dialogueReports.Clear();
        _dialogueSourceCancellation = cancellationToken;
        _dialogueRetired = cancellationToken.Register(() => DispatcherQueue.TryEnqueue(() =>
        {
            if (_disposed || !cancellationToken.IsCancellationRequested || cancellationToken != _dialogueSourceCancellation) return;
            RetireScriptExports();
            _scriptPresentation = null;
            _textPresentation = null;
            ClearScriptCatalog();
            DetailsPane.Clear();
            _objectRecord.Clear();
            ResetDialogueAudio();
        }));
    }

    /// <summary>Cancels row resolution and detaches the player before publishing new details.</summary>
    private void ResetDialogueAudio()
    {
        _dialogueTrace?.RetirePlayer();
        ResetDialogueExportSelection();
        _dialogueVersion++;
        _dialogueWork?.Cancel();
        _dialogueWork = null;
        TrackDialogue(RetireDialogueAsync());
    }

    /// <summary>Resolves a row and prepares a verified source without automatically starting its voice.</summary>
    /// <param name="line">The authored row selected in the current dialogue table.</param>
    /// <returns>Completion after the current row's binding and any paused preview are prepared.</returns>
    private async Task ShowDialogueAudioAsync(ScriptLineRow line)
    {
        if (_disposed || !_detailsActivity.IsActive || _dialogueRowsSnapshot is not { } snapshot ||
            _currentTable is not { Table.Kind: ScriptTableKind.Dialogue } table || line.Line.Index == 0) return;
        var version = _dialogueVersion;
        using var work = CancellationTokenSource.CreateLinkedTokenSource(_dialogueSourceCancellation);
        _dialogueWork = work;
        var token = work.Token;
        _dialogueExportRowVisible = true;
        RefreshDialogueExportAvailability();
        DialoguePreview.ShowStatus(DocumentText.Resource("Dialogue.AudioResolving"));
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
                    DialoguePreview.SetStatus(DocumentText.Resource("Dialogue.AudioTableChanged"));
                    return;
                }
                _dialogueReports[table.Path] = report;
            }
            if (!IsDialogueCurrent(version, snapshot) || token.IsCancellationRequested) return;
            var binding = report.Rows.Single(row => row.LineIndex == line.Line.Index);
            ShowDialogueEvidence(table, line, report);
            DialoguePreview.ShowStatus(DocumentText.Resource(binding.Status switch
            {
                BindingStatus.Matched => "Dialogue.AudioMatched",
                BindingStatus.Missing => "Dialogue.AudioMissing",
                BindingStatus.Ambiguous => "Dialogue.AudioAmbiguous",
                _ => "Dialogue.AudioUnsupported"
            }), binding.ExpectedPath);
            if (binding.Status != BindingStatus.Matched) return;
            var candidate = binding.Candidates.Single();
            _dialogueExportCandidate = candidate;
            _dialogueExportSnapshot = snapshot;
            RefreshDialogueExportAvailability();
            _dialogueTrace?.Record(string.Create(CultureInfo.InvariantCulture, $"evidence-before-replace(request={version})"));
            await DialoguePreview.ReplaceAsync(
                preparationToken => PrepareDialogueAsync(candidate, snapshot, version, preparationToken),
                cancellationToken: snapshot.CancellationToken);
            _dialogueTrace?.AfterReplace(string.Create(CultureInfo.InvariantCulture, $"post-replace(request={version})"));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested || _disposed || version != _dialogueVersion)
        {
            // A retired row cannot overwrite the current row's binding or resume its voice.
        }
        catch (Exception ex)
        {
            if (IsDialogueCurrent(version, snapshot))
                DialoguePreview.SetStatus(DocumentText.Raw(ex.Message));
        }
        finally
        {
            if (ReferenceEquals(_dialogueWork, work)) _dialogueWork = null;
        }
    }

    /// <summary>Refreshes the admitted line's existing details without changing voice eligibility or the original inspection target.</summary>
    /// <param name="table">The exact table whose digest and current source were checked before this synchronous publication.</param>
    /// <param name="line">The original selected line occurrence.</param>
    /// <param name="report">The retained report for those table bytes.</param>
    /// <remarks>Shared document admission failures retain the original details and are reported independently of playback.</remarks>
    private void ShowDialogueEvidence(ScriptTableRow table, ScriptLineRow line, DialogueAudioReport report)
    {
        if (_scriptPresentation is not { } presentation) return;
        try { ShowDocument(presentation.Line(table.Table, line.Line, report, table.Sha256), preserveView: true); }
        catch (ArgumentException error) { Workflow.Window.ReportFailure(nameof(ScriptsTab), error); }
    }

    /// <summary>Checks both row identity and the window's source generation before publishing asynchronous results.</summary>
    /// <param name="version">The row revision captured before reading.</param>
    /// <param name="snapshot">The source generation whose bytes and companions were resolved.</param>
    /// <returns>True only while this row and source still own the visible details.</returns>
    private bool IsDialogueCurrent(int version, BrowserSnapshot snapshot)
        => !_disposed && _detailsActivity.IsActive && version == _dialogueVersion && ReferenceEquals(snapshot, _dialogueRowsSnapshot) &&
           _folder?.IsCurrent(snapshot) == true;

    /// <summary>Transfers a verified voice and source lease through Windows-first playback and its deferred shared waveform preparation.</summary>
    /// <param name="candidate">The single voice identity and hash accepted by the game-specific resolver.</param>
    /// <param name="snapshot">The source whose table selected this voice.</param>
    /// <param name="version">The selected row revision.</param>
    /// <param name="cancellationToken">Shared preparation cancellation, including source retirement.</param>
    /// <returns>Native or shared decoded input owning its verified temporary file and source lease.</returns>
    /// <exception cref="OperationCanceledException">The source or selected row was replaced.</exception>
    /// <exception cref="InvalidOperationException">An earlier discarded input still requires cleanup.</exception>
    /// <exception cref="AggregateException">Preparation and independent input cleanup both failed.</exception>
    private async Task<PreparedMediaInput> PrepareDialogueAsync(DialogueAudioCandidate candidate,
        BrowserSnapshot snapshot, int version, CancellationToken cancellationToken)
    {
        ThrowIfDialogueCleanupPending();
        var mediaDecoders = Workflow.MediaDecoders;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _dialogueInputRetirement = Task.WhenAll(_dialogueInputRetirement, completion.Task);
        BrowserLease? lease = null;
        DialogueAudioResult? prepared = null;
        PreparedMediaInput? input = null;
        try
        {
            lease = _folder?.AcquireCurrent();
            if (lease is null || !ReferenceEquals(lease.Snapshot, snapshot) || !IsDialogueCurrent(version, snapshot))
                throw new OperationCanceledException("The dialogue source or row was replaced.", cancellationToken);
            prepared = await AweOperations.PrepareDialogueAudioAsync(new(candidate), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsDialogueCurrent(version, snapshot))
                throw new OperationCanceledException("The dialogue source or row was replaced.", cancellationToken);
            ThrowIfDialogueCleanupPending();
            var path = prepared.FilePath;
            var originalName = Path.GetFileName(candidate.Audio.Origin == AudioOrigin.LooseFile
                ? candidate.Audio.SourcePath : candidate.Audio.Name);
            if (string.IsNullOrWhiteSpace(originalName)) originalName = Path.GetFileName(path);
            var mediaInput = new MediaDecoderInput(path, originalName);
            var inputOwner = new MediaInputOwner(prepared, lease);
            // Ownership transfers before asynchronous native admission or optional decoder fallback can fail.
            prepared = null;
            lease = null;
            input = await WindowsFirstMediaInput.CreateAsync(mediaInput, inputOwner, mediaDecoders, _waveformCacheOptions, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsDialogueCurrent(version, snapshot))
                throw new OperationCanceledException("The dialogue source or row was replaced.", cancellationToken);
            ThrowIfDialogueCleanupPending();
            return input;
        }
        catch (Exception failure)
        {
            IAsyncDisposable? owner = input;
            if (lease is not null)
            {
                if (prepared is null && PreparedMediaFile.GetInputRetirement(failure) is { } partialFile)
                {
                    // Preparation already attempted this cleanup; retain its order without an implicit retry.
                    _dialogueInputs.RetainFailed(new MediaInputOwner(partialFile, lease));
                    completion.TrySetException(failure);
                    throw;
                }
                owner = prepared is null ? lease : new MediaInputOwner(prepared, lease);
            }
            var cleanup = _dialogueInputs.Own(owner);
            try { if (cleanup is not null) await cleanup.DisposeAsync(); }
            catch (Exception cleanupFailure)
            {
                completion.TrySetException(cleanupFailure);
                throw new AggregateException("Dialogue preparation and input cleanup failed.", failure, cleanupFailure);
            }
            throw;
        }
        finally
        {
            // The factory marker is published before acquisition and settles only after partial cleanup.
            completion.TrySetResult();
        }
    }

    /// <summary>Prevents native admission while a discarded factory input still requires cleanup.</summary>
    /// <exception cref="InvalidOperationException">An earlier local input has not retired.</exception>
    private void ThrowIfDialogueCleanupPending()
    {
        if (_dialogueInputs.HasPending)
            throw new InvalidOperationException("Previous dialogue input cleanup must complete before another preview.");
    }

    /// <summary>Retains already-observed operational work until window teardown drains its ownership.</summary>
    /// <param name="task">A resolution or cleanup task that handles its own operational failures.</param>
    private void TrackDialogue(Task task)
    {
        _dialoguePending.RemoveAll(item => item.IsCompleted);
        _dialoguePending.Add(task);
    }

    /// <summary>Detaches obsolete playback immediately and reports cleanup failures without changing a newer row.</summary>
    /// <returns>Completion after the synchronously cleared composite retires its previous native input.</returns>
    private async Task RetireDialogueAsync()
    {
        try { await DialoguePreview.ClearAsync(); }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning("Dialogue preview cleanup failed: {0}", ex);
        }
    }

    /// <summary>Whether catalog, dialogue and contents ownership have retired after all preparations drained.</summary>
    internal bool FolderSourceRetired => ScriptContentsRetired && !_dialogueInputs.HasPending &&
        _dialogueInputRetirement.IsCompletedSuccessfully && _folder?.IsRetired != false;

    /// <summary>Retries contents, discarded dialogue inputs and catalog ownership after the original shutdown drains.</summary>
    /// <returns>Completion after every independent owner group has received its cleanup attempt.</returns>
    /// <exception cref="AggregateException">One or more retained inputs could not retire.</exception>
    internal async ValueTask RetireFolderSourceAsync()
    {
        Task folderRetirement;
        try { folderRetirement = _folder?.DisposeAsync().AsTask() ?? Task.CompletedTask; }
        catch (Exception failure) { folderRetirement = Task.FromException(failure); }
        if (_dialogueDisposal is { } shutdown)
            await shutdown.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext |
                                          ConfigureAwaitOptions.SuppressThrowing);
        List<Exception> failures = [];
        try { await RetryDialogueInputsAsync(); }
        catch (Exception failure) { failures.Add(failure); }
        try
        {
            await RetryScriptContentsAsync();
        }
        catch (Exception failure)
        {
            failures.Add(failure);
        }
        try { await folderRetirement; }
        catch (Exception failure) { failures.Add(failure); }
        if (failures.Count > 0) throw new AggregateException("Scripts source cleanup remains incomplete.", failures);
    }

    /// <summary>Retries only failed local owners after every published factory and its initial cleanup settle.</summary>
    /// <returns>Completion after retained local inputs retire without replaying preparation or adopted native teardown.</returns>
    private async Task RetryDialogueInputsAsync()
    {
        Task retirement;
        do
        {
            retirement = _dialogueInputRetirement;
            await retirement.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext |
                                            ConfigureAwaitOptions.SuppressThrowing);
            await _dialogueInputs.RetryFailedAsync();
        } while (!ReferenceEquals(retirement, _dialogueInputRetirement));
        _dialogueInputRetirement = Task.CompletedTask;
    }

    /// <summary>Detaches panel layout and attempts every subscription and player cleanup before reporting collected failures.</summary>
    /// <returns>Completion after owned reads and playback retire; accumulated cleanup failures are reported together.</returns>
    /// <exception cref="AggregateException">One or more cleanup operations failed after the remaining owners were visited.</exception>
    private async Task DisposeDialogueAudioAsync()
    {
        _dialogueTrace?.Dispose();
        _disposed = true;
        _dialogueVersion++;
        Loaded -= OnLoaded;
        List<Exception> failures = [];
        try { _detailsActivity.Dispose(); }
        catch (Exception ex) { failures.Add(ex); }
        Workspace.InspectorPanel.CollapsedChanged -= OnDetailsPanelCollapsedChanged;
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
        try { RetireItemTable(); }
        catch (Exception ex) { failures.Add(ex); }
        try { Workspace.Dispose(); }
        catch (Exception ex) { failures.Add(ex); }
        try { DetailsPane.Dispose(); }
        catch (Exception ex) { failures.Add(ex); }
        try { _objectRecord.Dispose(); }
        catch (Exception ex) { failures.Add(ex); }
        try { await _dialogueRetired.DisposeAsync(); }
        catch (Exception ex) { failures.Add(ex); }
        Task folderRetirement;
        try { folderRetirement = _folder?.DisposeAsync().AsTask() ?? Task.CompletedTask; }
        catch (Exception ex) { folderRetirement = Task.FromException(ex); }
        try { if (_dialogueWork is { } work) await work.CancelAsync(); }
        catch (Exception ex) { failures.Add(ex); }
        try { await DialoguePreview.DisposeAsync(); }
        catch (Exception ex) { failures.Add(ex); }
        var drain = Task.WhenAll(_dialoguePending.Append(folderRetirement).Append(_dialogueInputRetirement));
        await drain.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        if (drain.Exception is { } drainFailures) failures.AddRange(drainFailures.InnerExceptions);
        // Pane lifetime cancellation is expected while an owned source scan drains.
        if (failures.Count > 0) throw new AggregateException("Dialogue preview teardown failed.", failures);
    }
}
