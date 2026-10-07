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

    /// <summary>Drains Shared preparation, native playback and waveform reads before its temporary input can retire.</summary>
    /// <returns>The complete old-session retirement, also awaited before the scan closes its borrowed source.</returns>
    private Task RetireWavePreviewAsync()
    {
        var session = _waveSession;
        _waveSession = null;
        _waveReady = false;
        if (session is null)
        {
            AudioPreview.Visibility = Visibility.Collapsed;
            return Task.CompletedTask;
        }
        session.Failed -= OnWavePreviewFailed;
        var retirement = session.DisposeAsync().AsTask();
        try { AudioPreview.Visibility = Visibility.Collapsed; }
        catch (Exception error) { return Task.WhenAll(retirement, Task.FromException(error)); }
        return retirement;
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
