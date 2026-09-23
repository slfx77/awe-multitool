using Slfx77.Multitool.Core.Playback;

namespace AweMultitool.Core.Operations;

/// <summary>Retains a verified preview file or reports a committed export that remains after disposal.</summary>
internal sealed class DialogueAudioResult : IAsyncDisposable
{
    private readonly PreparedMediaFile? _prepared;

    /// <summary>Transfers optional temporary-file ownership after verification and publication succeed.</summary>
    /// <param name="filePath">The independent verified file or permanent export destination.</param>
    /// <param name="prepared">The preview owner, or null for a permanent export.</param>
    internal DialogueAudioResult(string filePath, PreparedMediaFile? prepared = null)
    {
        FilePath = filePath;
        _prepared = prepared;
    }

    /// <summary>The complete verified file; preview paths remain valid until disposal.</summary>
    public string FilePath { get; }

    /// <summary>Deletes only an owned preview file, leaving committed exports unchanged.</summary>
    /// <returns>Completion after the preview owner has retired.</returns>
    public ValueTask DisposeAsync() => _prepared?.DisposeAsync() ?? ValueTask.CompletedTask;
}
