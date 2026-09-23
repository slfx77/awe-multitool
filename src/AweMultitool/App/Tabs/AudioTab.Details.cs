using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Presentation.Audio;
using Microsoft.UI.Xaml.Controls;

namespace AweMultitool;

/// <summary>Adapts selected sound metadata to the retained shared native detail presentation.</summary>
public sealed partial class AudioTab
{
    /// <summary>Publishes source-bound facts, loops, cues and credits without giving Shared an application record.</summary>
    /// <param name="reference">The original selected source occurrence, independent of its display name.</param>
    /// <param name="wave">Metadata parsed from the immutable selected playback file.</param>
    private void UpdateDetails(AudioRef reference, WaveFile wave)
    {
        if (_disposed || _selectedSnapshot is not { } snapshot || _folder?.IsCurrent(snapshot) != true ||
            snapshot.CancellationToken.IsCancellationRequested) return;
        DetailsPane.SetDocument(AudioDetailsPresentation.Create(reference, wave, snapshot, snapshot.Generation),
            sourceCancellation: snapshot.CancellationToken);
    }

    /// <summary>Refreshes the existing player caption without replacing its source, clock or waveform.</summary>
    /// <param name="wave">The unchanged selected original metadata.</param>
    private void UpdatePlayingFormat(WaveFile wave) => UiText.SetValue(NowPlayingFormat, TextBlock.TextProperty,
        AudioDetailsPresentation.Format(wave.Format).Resolve(Workflow.Window.Localization.Language.Catalog));
}
