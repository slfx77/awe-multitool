using AweMultitool.Core.Operations;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.WinUI.Playback;

namespace AweMultitool;

/// <summary>Adapts recovered WAVE selections to the existing native player, waveform and decoder ownership.</summary>
public sealed partial class RecoveryTab
{
    private readonly MediaWaveformCacheOptions? _waveformCacheOptions =
        MediaWaveformCacheOptions.ForApplication("AweMultitool");
    private NativeMediaSession? _waveSession;
    private NativeMediaSession? _retiringWaveSession;
    private Task? _waveShutdown;
    private Task _waveRetirement = Task.CompletedTask;
    private bool _waveReady;
    private bool _wavePlaybackFailed;

    /// <summary>Copies only the retained occurrence, then transfers its independent input to Windows-first playback.</summary>
    /// <param name="row">The exact logical selection whose scan remains responsible for the borrowed handle.</param>
    /// <param name="request">The source and asset captured before any asynchronous retirement boundary.</param>
    /// <param name="version">The current selection generation.</param>
    /// <returns>Completion after paused native admission or localized failure; Shared owns canceled results.</returns>
    private async Task PrepareWavePreviewAsync(RecoveryAssetRow row, CarvedWavePreviewRequest request, int version)
    {
        try
        {
            await _previewRetirement;
            if (!CanPreview(row, version)) return;
            if (_retiringWaveSession is not null)
            {
                throw new InvalidOperationException("The previous recovered audio input has not retired.");
            }
            var decoders = _context!.MediaDecoders;
            var session = new NativeMediaSession(AudioPreview);
            _waveSession = session;
            _waveReady = false;
            _wavePlaybackFailed = false;
            session.Failed += OnWavePreviewFailed;
            ImagePreview.Visibility = Visibility.Collapsed;
            AudioPreview.Visibility = Visibility.Visible;
            UiText.Bind(PreviewStatus, TextBlock.TextProperty, "Recovery.Preview.AudioLoading");
            PreviewStatus.Visibility = Visibility.Visible;
            await session.ReplaceAsync(async token =>
            {
                AudioPreviewSelection? selected = await AweOperations.PrepareCarvedWaveAsync(request, token);
                try
                {
                    token.ThrowIfCancellationRequested();
                    var input = new MediaDecoderInput(selected.File.FilePath, request.Asset.SuggestedName + ".wav");
                    var owner = selected;
                    selected = null;
                    // Windows-first owns the immutable input on entry, including cancellation and failed admission.
                    var prepared = await WindowsFirstMediaInput.CreateAsync(input, owner, decoders,
                        _waveformCacheOptions, token);
                    if (prepared.MediaMetadata is not { AudioTrackCount: > 0 })
                    {
                        var failure = new InvalidDataException("The recovered WAVE has no supported audio track.");
                        try { await prepared.DisposeAsync(); }
                        catch (Exception cleanup)
                        {
                            failure.Data[WindowsFirstMediaInput.CleanupFailureDataKey] = cleanup;
                            failure.Data[WindowsFirstMediaInput.RetirementDataKey] = prepared;
                        }
                        throw failure;
                    }
                    return prepared;
                }
                finally
                {
                    if (selected is not null) await selected.DisposeAsync();
                }
            }, autoPlay: false);
            if (CanPreview(row, version) && ReferenceEquals(_waveSession, session) &&
                session.Player is not null && !_wavePlaybackFailed)
            {
                _waveReady = true;
                _previewRow = row;
                UiText.Bind(PreviewStatus, TextBlock.TextProperty, "Recovery.Preview.AudioReady");
            }
        }
        catch (Exception error)
        {
            if (CanPreview(row, version)) PresentPreviewFailure(error);
        }
    }

    /// <summary>Retains the exact old session and its first shutdown before explicitly retrying safely closed input prerequisites.</summary>
    /// <returns>The current audio retirement attempt, distinct from permanent preview job, shape and channel failures.</returns>
    /// <remarks>A running first shutdown or retry is shared, never restarted. A later owner-triggered call may retry
    /// only after both the original shutdown and current attempt have settled. Shared keeps permanent native/decoded
    /// failures blocking; the original shutdown task and cause remain separate from a retry's result.</remarks>
    private Task RetireWavePreviewAsync()
    {
        var session = _waveSession;
        _waveReady = false;
        if (session is not null)
        {
            if (_retiringWaveSession is not null)
            {
                throw new InvalidOperationException("A recovered audio session is still awaiting retirement.");
            }
            _waveSession = null;
            _retiringWaveSession = session;
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _waveRetirement = completion.Task;
            session.Failed -= OnWavePreviewFailed;
            Task shutdown;
            try { shutdown = session.DisposeAsync().AsTask(); }
            catch (Exception error) { shutdown = Task.FromException(error); }
            _waveShutdown = shutdown;
            _ = CompleteWaveRetirementAsync(session, shutdown, completion);
        }
        else if (_retiringWaveSession is { } pending && _waveShutdown is { IsCompleted: true } &&
                 _waveRetirement.IsCompleted)
        {
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _waveRetirement = completion.Task;
            Task retry;
            try { retry = pending.RetryInputCleanupAsync(); }
            catch (Exception error) { retry = Task.FromException(error); }
            _ = CompleteWaveRetirementAsync(pending, retry, completion);
        }
        try { AudioPreview.Visibility = Visibility.Collapsed; }
        catch (Exception error)
        {
            // A presentation fault is permanent debt, not a retryable input-cleanup result.
            _previewPermanentRetirement = Task.WhenAll(_previewPermanentRetirement, Task.FromException(error));
        }
        return _waveRetirement;
    }

    /// <summary>Clears only the exact retained session after Shared confirms every shutdown prerequisite retired.</summary>
    /// <param name="session">The original session, never reconstructed or replaced while cleanup is pending.</param>
    /// <param name="retirement">Its initial shutdown or an explicit input-only retry after that shutdown settled.</param>
    /// <param name="completion">The attempt marker published before any native or cleanup callback can reenter.</param>
    /// <returns>Completion after publishing the actual outcome; failed or canceled retirement retains the original session.</returns>
    private async Task CompleteWaveRetirementAsync(NativeMediaSession session, Task retirement,
        TaskCompletionSource completion)
    {
        try
        {
            await retirement;
            if (ReferenceEquals(_retiringWaveSession, session))
            {
                _retiringWaveSession = null;
            }
            completion.TrySetResult();
        }
        catch (OperationCanceledException error) when (retirement.IsCanceled)
        {
            completion.TrySetCanceled(error.CancellationToken);
        }
        catch (Exception error) { completion.TrySetException(error); }
    }

    /// <summary>Reports only the current native session's failure without changing scan findings or export choices.</summary>
    /// <param name="sender">The original native session, checked against the currently retained owner.</param>
    /// <param name="message">Shared's existing native or fallback-decoder failure text.</param>
    private void OnWavePreviewFailed(object? sender, string message)
    {
        if (_disposed || !ReferenceEquals(sender, _waveSession)) return;
        _wavePlaybackFailed = true;
        PresentPreviewFailure(new InvalidDataException(message));
    }
}
