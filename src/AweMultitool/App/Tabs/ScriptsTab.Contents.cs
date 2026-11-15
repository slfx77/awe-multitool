// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Browsing;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Lifetime;
using Slfx77.Multitool.WinUI.Layout;

namespace AweMultitool;

/// <summary>Connects original script files to the shared bounded text and hex inspector.</summary>
public sealed partial class ScriptsTab
{
    private readonly PresentationActivity _contentsActivity;
    private readonly RetainedAsyncDisposal _contentsInputs = new();
    private Task _contentsInputRetirement = Task.CompletedTask;
    private bool _contentsViewRetired;
    private ListRow? _contentsFile;
    private BrowserSnapshot? _contentsSnapshot;
    private CancellationTokenSource? _contentsPreparation;
    private int _contentsVersion;
    private bool _contentsLoaded;

    /// <summary>Changes the original-file identity only when the logical file or source changes.</summary>
    private void UpdateScriptContentsSelection()
    {
        if (ReferenceEquals(_contentsFile, _selectedFile) &&
            ReferenceEquals(_contentsSnapshot, _dialogueRowsSnapshot)) return;
        ClearScriptContents();
        if (_selectedFile is null || _dialogueRowsSnapshot is not { } snapshot ||
            _folder?.IsCurrent(snapshot) != true || ScriptContentsPath(_selectedFile) is not { } path) return;
        _contentsFile = _selectedFile;
        _contentsSnapshot = snapshot;
        UiText.SetValue(ContentsPath, TextBlock.TextProperty, path);
        UpdateScriptContentsPresentation();
    }

    /// <summary>Returns the original file behind a parsed level, decoded table or structured text row.</summary>
    /// <param name="file">The retained logical file selection.</param>
    /// <returns>The original physical path, or null for a row without file contents.</returns>
    private static string? ScriptContentsPath(ListRow file) => file switch
    {
        ScriptFileRow level => level.Entry.Path,
        ScriptTableRow table => table.Path,
        Gen4TextFileRow text => text.Source.Path,
        _ => null
    };

    /// <summary>Cancels hidden preparation and retains adopted pages across navigation and panel collapse.</summary>
    private void UpdateScriptContentsPresentation()
    {
        if (!_constructed || _disposed) return;
        var active = _contentsActivity.IsActive;
        ContentsView.SetPresentationActive(active);
        if (!active) _contentsPreparation?.Cancel();
        else if (!_contentsLoaded && _contentsPreparation is null && _contentsFile is { } file &&
                 _contentsSnapshot is { } snapshot && _root is { } root && ScriptContentsPath(file) is { } path &&
                 _folder?.IsCurrent(snapshot) == true)
            TrackDialogue(PrepareScriptContentsAsync(root, path, snapshot, _contentsVersion));
    }

    /// <summary>Admits a selected file lazily and transfers its retained source to the shared inspector.</summary>
    /// <param name="root">The accepted catalog root.</param>
    /// <param name="path">The original selected file, including its directory identity.</param>
    /// <param name="snapshot">The source generation that published the file selection.</param>
    /// <param name="version">The selection revision captured before admission.</param>
    /// <returns>Completion after admission or cancellation and retirement of untransferred ownership.</returns>
    private async Task PrepareScriptContentsAsync(string root, string path, BrowserSnapshot snapshot, int version)
    {
        using var work = CancellationTokenSource.CreateLinkedTokenSource(snapshot.CancellationToken, _scriptsLifetime.Token);
        _contentsPreparation = work;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _contentsInputRetirement = Task.WhenAll(_contentsInputRetirement, completion.Task);
        var token = work.Token;
        BrowserLease? lease = null;
        AssetContentReader? reader = null;
        var canceled = false;
        try
        {
            UiText.Bind(ContentsStatus, TextBlock.TextProperty, "Scripts.Contents.Loading");
            ThrowIfContentsCleanupPending();
            lease = _folder?.AcquireCurrent();
            if (lease is null || !ReferenceEquals(lease.Snapshot, snapshot) || !IsScriptContentsCurrent(version, snapshot)) return;
            reader = await ScriptContentSource.CreateReaderAsync(lease, root, path, token);
            lease = null;
            token.ThrowIfCancellationRequested();
            if (!IsScriptContentsCurrent(version, snapshot)) return;
            ThrowIfContentsCleanupPending();
            // SetReaderAsync takes ownership synchronously, including failed or canceled transitions.
            var adopted = ContentsView.SetReaderAsync(reader);
            reader = null;
            _contentsLoaded = true;
            await adopted;
            if (IsScriptContentsCurrent(version, snapshot))
                UiText.SetValue(ContentsStatus, TextBlock.TextProperty, "");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested || !IsScriptContentsCurrent(version, snapshot))
        {
            canceled = true;
        }
        catch (Exception exception)
        {
            if (IsScriptContentsCurrent(version, snapshot))
            {
                UiText.SetValue(ContentsStatus, TextBlock.TextProperty, exception.Message);
                Workflow.Window.ReportFailure(nameof(ScriptsTab), exception);
            }
        }
        finally
        {
            try
            {
                // Successful admission transfers the lease into the reader; never release it separately.
                var cleanup = _contentsInputs.Own((IAsyncDisposable?)reader ?? lease);
                if (cleanup is not null)
                {
                    await cleanup.DisposeAsync();
                }
            }
            catch (Exception exception)
            {
                completion.TrySetException(exception);
                Workflow.Window.ReportFailure(nameof(ScriptsTab), exception);
            }
            finally
            {
                completion.TrySetResult();
                if (ReferenceEquals(_contentsPreparation, work)) _contentsPreparation = null;
            }
        }
        // Rapid hide/show may cancel admission before the shared view owns a reader.
        if (canceled && IsScriptContentsCurrent(version, snapshot)) UpdateScriptContentsPresentation();
    }

    /// <summary>Rejects new contents admission while a discarded local input still requires cleanup.</summary>
    /// <exception cref="InvalidOperationException">An earlier local reader or lease has not retired.</exception>
    private void ThrowIfContentsCleanupPending()
    {
        if (_contentsInputs.HasPending)
        {
            throw new InvalidOperationException("Previous script contents cleanup must complete before another preview.");
        }
    }

    /// <summary>Reports ownership completion only after the view and every local preparation have retired.</summary>
    private bool ScriptContentsRetired => _contentsViewRetired && !_contentsInputs.HasPending &&
        _contentsInputRetirement.IsCompletedSuccessfully;

    /// <summary>Retries local inputs and the shared view after the original pane shutdown has drained.</summary>
    /// <returns>Completion after both independent owner groups receive one explicit cleanup attempt.</returns>
    /// <exception cref="AggregateException">A retained local input or contents reader could not retire.</exception>
    private async Task RetryScriptContentsAsync()
    {
        List<Exception> failures = [];
        try
        {
            Task retirement;
            do
            {
                retirement = _contentsInputRetirement;
                await retirement.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext |
                                                ConfigureAwaitOptions.SuppressThrowing);
                await _contentsInputs.RetryFailedAsync();
            } while (!ReferenceEquals(retirement, _contentsInputRetirement));
            _contentsInputRetirement = Task.CompletedTask;
        }
        catch (Exception failure)
        {
            failures.Add(failure);
        }
        try
        {
            await RetireScriptContentsViewAsync();
        }
        catch (Exception failure)
        {
            failures.Add(failure);
        }
        if (failures.Count > 0)
        {
            throw new AggregateException("Script contents cleanup remains incomplete.", failures);
        }
    }

    /// <summary>Retires adopted readers through the shared view's existing retryable disposal.</summary>
    /// <returns>Completion after the view drains all reads and releases its retained readers.</returns>
    private async Task RetireScriptContentsViewAsync()
    {
        _contentsViewRetired = false;
        await ContentsView.DisposeAsync();
        _contentsViewRetired = true;
    }

    /// <summary>Rejects late completions after file selection, source replacement or window retirement.</summary>
    /// <param name="version">The captured file-selection revision.</param>
    /// <param name="snapshot">The captured source generation.</param>
    /// <returns>Whether this result still belongs to the retained contents panel.</returns>
    private bool IsScriptContentsCurrent(int version, BrowserSnapshot snapshot) => !_disposed &&
        version == _contentsVersion && ReferenceEquals(snapshot, _contentsSnapshot) && _folder?.IsCurrent(snapshot) == true;

    /// <summary>Detaches the previous file immediately while asynchronously draining its bounded reads.</summary>
    private void ClearScriptContents()
    {
        _contentsVersion++;
        _contentsPreparation?.Cancel();
        _contentsPreparation = null;
        _contentsFile = null;
        _contentsSnapshot = null;
        _contentsLoaded = false;
        UiText.SetValue(ContentsPath, TextBlock.TextProperty, "");
        UiText.SetValue(ContentsStatus, TextBlock.TextProperty, "");
        TrackDialogue(RetireScriptContentsAsync());
    }

    /// <summary>Observes shared reader retirement failures through the existing window diagnostics.</summary>
    /// <returns>Completion after the detached reader and its lease retire.</returns>
    private async Task RetireScriptContentsAsync()
    {
        try { await ContentsView.ClearAsync(); }
        catch (Exception exception) { Workflow.Window.ReportFailure(nameof(ScriptsTab), exception); }
    }

    /// <summary>Forwards shared page and search failures without replacing its native error presentation.</summary>
    /// <param name="sender">The shared contents inspector.</param>
    /// <param name="exception">The failure already displayed by the inspector.</param>
    private void OnScriptContentsFailed(object? sender, Exception exception)
        => Workflow.Window.ReportFailure(nameof(ScriptsTab), exception);

    /// <summary>Stops observation and drains the shared reader before its retained source is released.</summary>
    /// <returns>Completion after all content-view ownership retires.</returns>
    /// <exception cref="AggregateException">Cleanup failures collected after all owners were visited.</exception>
    private async Task DisposeScriptContentsAsync()
    {
        _contentsVersion++;
        List<Exception> failures = [];
        try { _contentsActivity.Dispose(); }
        catch (Exception exception) { failures.Add(exception); }
        try
        {
            if (_contentsPreparation is { } preparation) await preparation.CancelAsync();
        }
        catch (Exception exception) { failures.Add(exception); }
        ContentsView.Failed -= OnScriptContentsFailed;
        try { await RetireScriptContentsViewAsync(); }
        catch (Exception exception) { failures.Add(exception); }
        try { await _contentsInputRetirement; }
        catch (Exception exception) { failures.Add(exception); }
        if (failures.Count > 0) throw new AggregateException("Script contents cleanup failed.", failures);
    }
}
