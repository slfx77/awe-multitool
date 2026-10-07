using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Presentation.Audio;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Media;

namespace AweMultitool;

/// <summary>Adapts selected sound metadata to the retained shared native detail presentation.</summary>
public sealed partial class AudioTab
{
    /// <summary>Publishes source-bound facts, loops, cues and credits without giving Shared an application record.</summary>
    /// <param name="reference">The original selected source occurrence, independent of its display name.</param>
    /// <param name="wave">Authored WAVE metadata, or null for an explicitly admitted encoded candidate.</param>
    /// <param name="metadata">Track and timing facts admitted by the common playback preparation, if available.</param>
    private void UpdateDetails(AudioRef reference, WaveFile? wave, MediaFileMetadata? metadata = null)
    {
        if (_disposed || _selectedSnapshot is not { } snapshot || _folder?.IsCurrent(snapshot) != true ||
            snapshot.CancellationToken.IsCancellationRequested) return;
        var document = wave is not null
            ? AudioDetailsPresentation.Create(reference, wave, snapshot, snapshot.Generation)
            : AudioDetailsPresentation.CreateEncoded(reference, metadata, snapshot, snapshot.Generation);
        DetailsPane.SetDocument(document,
            sourceCancellation: snapshot.CancellationToken);
    }

    /// <summary>Refreshes the existing player caption without replacing its source, clock or waveform.</summary>
    /// <param name="wave">The unchanged authored WAVE metadata, when present.</param>
    /// <param name="metadata">Only verified track facts from the current immutable prepared input.</param>
    private void UpdatePlayingFormat(WaveFile? wave, MediaFileMetadata? metadata = null) =>
        UiText.SetValue(NowPlayingFormat, TextBlock.TextProperty,
            (wave is not null ? AudioDetailsPresentation.Format(wave.Format)
                : AudioDetailsPresentation.EncodedFormat(metadata)).Resolve(Workflow.Window.Localization.Language.Catalog));
}
