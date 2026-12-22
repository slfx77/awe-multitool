using AweMultitool.Core.Formats.Script;
using AweMultitool.Core.Operations;
using AweMultitool.Core.Presentation.Dialogue;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Concurrency;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Lifetime;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Playback;
using Slfx77.Multitool.WinUI.Playback;
using Slfx77.Multitool.WinUI.Workspaces;

namespace AweMultitool;

/// <summary>Resolves the selected original LCP voice and owns its native preview and verified export.</summary>
internal sealed class DialogueVoiceController : IAsyncDisposable
{
    private readonly WindowWorkflowContext _context;
    private readonly NativeDialoguePreview _preview = new() { ShowsHeading = false };
    private readonly Button _export = new() { Visibility = Visibility.Collapsed };
    private readonly LatestOnlyJob _resolve = new(1);
    private readonly RetainedAsyncDisposal _inputRetirement = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Dictionary<string, DialogueAudioReport> _reports = new(StringComparer.Ordinal);
    private BrowserSnapshot? _snapshot;
    private AweDialogueLineSource? _row;
    private DialogueAudioCandidate? _candidate;
    private Task? _exportTask;
    private bool _disposed;

    internal DialogueVoiceController(WindowWorkflowContext context)
    {
        _context = context;
        var localization = context.Window.Localization;
        _preview.Initialize(localization, DocumentText.Resource("Gui.ScriptsTab.Dialogueaudio.Text"), "AWE.Dialogue.Voice");
        AutomationProperties.SetAutomationId(_export, "AWE.Dialogue.Voice.Export");
        localization.Bind(_export, ContentControl.ContentProperty, "Scripts.Dialogue.Export");
        _export.Click += OnExport;
        View = new StackPanel
        {
            Spacing = 8,
            Margin = new Thickness(WorkspaceMetrics.Inset, WorkspaceMetrics.Inset, WorkspaceMetrics.Inset, 0),
            Children = { _preview, _export }
        };
    }

    internal StackPanel View { get; }

    internal void Select(BrowserSnapshot? snapshot, AweDialogueLineSource? row)
    {
        if (_disposed || ReferenceEquals(snapshot, _snapshot) && ReferenceEquals(row, _row)) return;
        if (snapshot is not null && !ReferenceEquals(snapshot, _snapshot)) _reports.Clear();
        _snapshot = snapshot;
        _row = row;
        _candidate = null;
        UpdateExport();
        _ = UpdateAsync(snapshot, row);
    }

    internal Task ResetSourceAsync()
    {
        Select(null, null);
        _reports.Clear();
        return Task.WhenAll(_resolve.CancelAndDrainAsync(), _preview.ClearAsync().AsTask());
    }

    private async Task UpdateAsync(BrowserSnapshot? snapshot, AweDialogueLineSource? row)
    {
        _resolve.Cancel();
        try
        {
            var retired = _preview.ClearAsync().AsTask();
            if (snapshot is null || row is not { SupportsVoice: true } || snapshot.CancellationToken.IsCancellationRequested)
            {
                await retired;
                return;
            }

            await _resolve.RunOwnedRetainedOnContextAsync(async token =>
            {
                await retired;
                token.ThrowIfCancellationRequested();
                _preview.ShowStatus(DocumentText.Resource("Dialogue.AudioResolving"));
                if (!_reports.TryGetValue(row.Table.Path, out var report))
                {
                    report = await Task.Run(() => DialogueAudioResolver.Load(row.Table.Path, token), token);
                    token.ThrowIfCancellationRequested();
                    if (!StringComparer.Ordinal.Equals(report.TableSha256, row.Table.Sha256))
                    {
                        _preview.SetStatus(DocumentText.Resource("Dialogue.AudioTableChanged"));
                        return;
                    }

                    _reports.Add(row.Table.Path, report);
                }

                var binding = report.Rows.FirstOrDefault(item => item.LineIndex == row.Index);
                _preview.ShowStatus(DocumentText.Resource(binding?.Status switch
                {
                    DialogueAudioStatus.Matched => "Dialogue.AudioMatched",
                    DialogueAudioStatus.Missing => "Dialogue.AudioMissing",
                    DialogueAudioStatus.Ambiguous => "Dialogue.AudioAmbiguous",
                    _ => "Dialogue.AudioUnsupported"
                }), binding?.ExpectedPath);
                if (binding is not { Status: DialogueAudioStatus.Matched }) return;

                var candidate = binding.Candidates.Single();
                _candidate = candidate;
                UpdateExport();
                await _preview.ReplaceAsync(preparation => PrepareAsync(candidate, snapshot, preparation), token);
            }, snapshot.AcquireLease(), snapshot.CancellationToken);
        }
        catch (OperationCanceledException) { }
        catch (Exception failure)
        {
            if (!_disposed && ReferenceEquals(snapshot, _snapshot) && ReferenceEquals(row, _row))
                _preview.SetStatus(DocumentText.Raw(failure.Message));
            else
                _context.Window.ReportFailure(nameof(DialogueVoiceController), failure);
        }
    }

    private async Task<PreparedMediaInput> PrepareAsync(DialogueAudioCandidate candidate, BrowserSnapshot snapshot,
        CancellationToken token)
    {
        if (_inputRetirement.HasPending) throw new InvalidOperationException("Previous dialogue input is still retiring.");
        BrowserLease? lease = snapshot.AcquireLease();
        IAsyncDisposable? ownedInput = lease;
        try
        {
            var prepared = await AweOperations.PrepareDialogueAudioAsync(new(candidate), token);
            var owner = new MediaInputOwner(prepared, lease);
            ownedInput = owner;
            lease = null;
            var input = new MediaDecoderInput(prepared.FilePath, Path.GetFileName(candidate.Audio.SourcePath));
            ownedInput = null;
            return await WindowsFirstMediaInput.CreateAsync(input, owner, _context.MediaDecoders, token);
        }
        catch (Exception failure)
        {
            if (lease is not null && PreparedMediaFile.GetInputRetirement(failure) is { } partial)
            {
                _inputRetirement.RetainFailed(new MediaInputOwner(partial, lease));
            }
            else if (failure.Data[WindowsFirstMediaInput.RetirementDataKey] is IAsyncDisposable nativeRetirement)
            {
                _inputRetirement.RetainFailed(nativeRetirement);
            }
            else if (ownedInput is not null && _inputRetirement.Own(ownedInput) is { } retirement)
            {
                try { await retirement.DisposeAsync(); }
                catch (Exception cleanup) { throw new AggregateException(failure, cleanup); }
            }

            throw;
        }
    }

    private async void OnExport(object sender, RoutedEventArgs args)
    {
        if (_disposed || _exportTask is { IsCompleted: false } ||
            _snapshot is not { } snapshot || _candidate is not { } candidate) return;
        _exportTask = ExportAsync(snapshot, candidate);
        UpdateExport();
        await _exportTask;
        UpdateExport();
    }

    private async Task ExportAsync(BrowserSnapshot snapshot, DialogueAudioCandidate candidate)
    {
        var status = _context.CaptureSourceStatus(snapshot);
        try
        {
            await using var lease = snapshot.AcquireLease();
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(snapshot.CancellationToken, _lifetime.Token);
            var format = _context.Window.Localization.Language.GetString("Scripts.Dialogue.WaveFormat");
            var name = Path.GetFileNameWithoutExtension(candidate.Audio.Name) + ".wav";
            var destination = await _context.Window.PickSaveFileAsync(name, format, [".wav"], lifetime.Token);
            if (destination is null) return;
            await using var written = await AweOperations.PrepareDialogueAudioAsync(new(candidate, destination), lifetime.Token);
            status.SetStatusResource("Scripts.Dialogue.Written", written.FilePath);
        }
        catch (OperationCanceledException) { }
        catch (Exception failure) { _context.Window.ReportFailure(nameof(DialogueVoiceController), failure); }
    }

    private void UpdateExport()
    {
        var matched = _candidate is not null && _context.Window.SupportsSaveFilePicker;
        _export.Visibility = matched ? Visibility.Visible : Visibility.Collapsed;
        _export.IsEnabled = !_disposed && matched && _exportTask is not { IsCompleted: false };
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        _export.Click -= OnExport;
        await _lifetime.CancelAsync();
        try
        {
            await Task.WhenAll(_resolve.DisposeAsync().AsTask(), _preview.DisposeAsync().AsTask(),
                _exportTask ?? Task.CompletedTask);
        }
        finally
        {
            _lifetime.Dispose();
            await _inputRetirement.RetryFailedAsync();
        }
    }
}
