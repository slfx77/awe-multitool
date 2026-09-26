namespace AweMultitool.Core.Browsing;

/// <summary>Retains ordinary filesystem replacement evidence independently of logical disc record names.</summary>
/// <param name="Path">The canonical selected input or resolved image path.</param>
/// <param name="Length">The original input byte count.</param>
/// <param name="ModifiedUtc">The original UTC filesystem modification time.</param>
internal sealed record DiscImageSourceStamp(string Path, long Length, DateTime ModifiedUtc)
{
    /// <summary>Captures one existing input before parsing begins.</summary>
    /// <param name="path">The canonical selected input or resolved image path.</param>
    /// <returns>The original length and modification time used throughout the retained snapshot.</returns>
    /// <exception cref="FileNotFoundException">The selected input is absent.</exception>
    internal static DiscImageSourceStamp Capture(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException("Disc source input is absent.", path);
        return new(path, info.Length, info.LastWriteTimeUtc);
    }

    /// <summary>Rejects deletion, replacement or ordinary modification without reopening or reparsing the image.</summary>
    /// <exception cref="IOException">The input's existence, length or modification time changed.</exception>
    internal void Verify()
    {
        var current = new FileInfo(Path);
        if (!current.Exists || current.Length != Length || current.LastWriteTimeUtc != ModifiedUtc)
            throw new IOException("The disc source changed after it was opened; refresh it before reading entries.");
    }
}
