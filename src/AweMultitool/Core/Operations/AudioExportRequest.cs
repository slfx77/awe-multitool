using AweMultitool.Core.Formats.Audio;

namespace AweMultitool.Core.Operations;

/// <summary>Captures one raw audio payload or source occurrence with its already planned destination.</summary>
/// <remarks>Payload storage and readers are borrowed until execution completes. Callers keep prepared bytes unchanged and serialize use of each reader.</remarks>
internal sealed class AudioExportRequest
{
    /// <summary>Captures an already read payload without copying or validating its contents.</summary>
    /// <param name="payload">The complete bytes to write verbatim, including any RIFF metadata.</param>
    /// <param name="outputDirectory">The caller's planned destination directory.</param>
    /// <param name="outputName">The planned relative name without the appended .wav extension.</param>
    /// <exception cref="ArgumentNullException">A destination argument is null.</exception>
    public AudioExportRequest(ReadOnlyMemory<byte> payload, string outputDirectory, string outputName)
    {
        ArgumentNullException.ThrowIfNull(outputDirectory);
        ArgumentNullException.ThrowIfNull(outputName);
        PreparedPayload = payload;
        OutputDirectory = outputDirectory;
        OutputName = outputName;
    }

    /// <summary>Captures an occurrence copied through a bounded cursor before publishing its destination.</summary>
    /// <param name="reader">The independently owned batch reader, borrowed until the job drains.</param>
    /// <param name="reference">The source file, offset and length admitted for this item.</param>
    /// <param name="outputDirectory">The caller's planned destination directory.</param>
    /// <param name="outputName">The planned relative name before the writer appends the occurrence's WAVE or original candidate extension.</param>
    /// <exception cref="ArgumentNullException">A reader, reference or destination argument is null.</exception>
    public AudioExportRequest(AudioExportReadSession reader, AudioRef reference, string outputDirectory, string outputName)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentNullException.ThrowIfNull(outputDirectory);
        ArgumentNullException.ThrowIfNull(outputName);
        Reader = reader;
        Reference = reference;
        OutputDirectory = outputDirectory;
        OutputName = outputName;
    }

    /// <summary>Gets the borrowed complete payload, or null when the request captures a file occurrence.</summary>
    public ReadOnlyMemory<byte>? PreparedPayload { get; }

    /// <summary>Gets the borrowed reader for a file occurrence, or null for prepared bytes.</summary>
    public AudioExportReadSession? Reader { get; }

    /// <summary>Gets the captured file occurrence, or null for prepared bytes.</summary>
    public AudioRef? Reference { get; }

    /// <summary>Gets the caller's planned destination directory.</summary>
    public string OutputDirectory { get; }

    /// <summary>Gets the planned relative name before the writer appends .wav or an encoded candidate's original extension.</summary>
    public string OutputName { get; }
}
