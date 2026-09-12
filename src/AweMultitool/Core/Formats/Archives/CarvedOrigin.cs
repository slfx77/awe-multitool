namespace AweMultitool.Core.Formats.Archives;

/// <summary>Where in the container an orphaned payload was found.</summary>
public enum CarvedOrigin
{
    /// <summary>Inside a range the directory's own free-block list names.</summary>
    FreeBlock,

    /// <summary>Inside a gap that no live chunk, the header, or the directory covers.</summary>
    UnreferencedGap
}