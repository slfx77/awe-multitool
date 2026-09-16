using AweMultitool.Core.Formats.Audio;
using Slfx77.Multitool.Core.Playback;

namespace AweMultitool.Core.Operations;

/// <summary>Retains one immutable selected sound and metadata parsed from those same prepared bytes.</summary>
/// <remarks>The selection owns the file's initial reference. Playback and loop preparation acquire independent
/// leases before awaiting, so replacing selection never deletes a file still used by native playback or decoding.</remarks>
internal sealed class AudioPreviewSelection : IAsyncDisposable
{
    /// <summary>Takes ownership of a successfully prepared file and its parsed metadata.</summary>
    /// <param name="file">The original WAVE, including all authored metadata.</param>
    /// <param name="wave">Metadata read from the immutable prepared file.</param>
    internal AudioPreviewSelection(PreparedMediaFile file, WaveFile wave)
    {
        File = file;
        Wave = wave;
    }

    /// <summary>Gets the selected original bytes, retained through leases by each dependent operation.</summary>
    internal PreparedMediaFile File { get; }

    /// <summary>Gets the original format, authored loops, cues and credits without retaining sample bytes.</summary>
    internal WaveFile Wave { get; }

    /// <summary>Retires the selection while existing playback and preparation leases finish independently.</summary>
    /// <returns>Completion after release of this selection's file reference.</returns>
    public ValueTask DisposeAsync() => File.DisposeAsync();
}
