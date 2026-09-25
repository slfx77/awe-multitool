namespace AweMultitool.Core.Browsing;

/// <summary>Immutable filesystem evidence shared by independently owned OMT entry streams.</summary>
/// <param name="Path">The original absolute container path.</param>
/// <param name="Length">The container length observed before strict parsing.</param>
/// <param name="Modified">The original last-write timestamp in UTC.</param>
/// <remarks>This detects ordinary replacement and modification. It is not a payload digest and cannot detect
/// an external writer deliberately preserving both length and timestamp.</remarks>
internal sealed record OmtSourceStamp(string Path, long Length, DateTime Modified)
{
    /// <summary>Requires refresh after the container disappears or its length or modification time changes.</summary>
    /// <exception cref="IOException">The source no longer matches its original filesystem evidence.</exception>
    internal void Verify()
    {
        var current = new FileInfo(Path);
        if (!current.Exists || current.Length != Length || current.LastWriteTimeUtc != Modified)
            throw new IOException("The OMT source changed after it was opened; refresh it before reading entries.");
    }
}
