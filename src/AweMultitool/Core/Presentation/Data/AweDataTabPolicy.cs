using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Presentation.DataTabs;

namespace AweMultitool.Core.Presentation.Data;

/// <summary>Supplies the Data tabs of the open source: a folder, or an archive opened as a file.</summary>
/// <remarks>Scripts stay inside Records and have no tab of their own.</remarks>
internal static class AweDataTabPolicy
{
    private static readonly EnumerationOptions AnyDepth = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.None
    };

    /// <summary>Lists the Data tabs of a source in Shared's standard order.</summary>
    /// <param name="archive">Whether the source is an archive or a disc image and not a folder.</param>
    /// <param name="hasDialogue">Whether the source holds dialogue tables.</param>
    /// <param name="hasActors">Whether a folder may hold actors. An archive never lists them.</param>
    /// <param name="hasUnused">Whether the source may hold unused content, as <c>MayHoldUnusedContent</c> answers.</param>
    /// <returns>Overview and Records for every source, the optional tabs asked for, and Reports for a folder only.</returns>
    internal static IReadOnlyList<string> VisibleFor(
        bool archive, bool hasDialogue = false, bool hasActors = false, bool hasUnused = false)
    {
        var tabs = new List<string>(6) { DataTabKeys.Overview, DataTabKeys.Records };
        if (hasDialogue)
        {
            tabs.Add(DataTabKeys.Dialogue);
        }

        if (hasActors && !archive)
        {
            tabs.Add(DataTabKeys.Actors);
        }

        if (hasUnused)
        {
            tabs.Add(DataTabKeys.Unused);
        }

        if (!archive)
        {
            tabs.Add(DataTabKeys.Reports);
        }

        return tabs.AsReadOnly();
    }

    /// <summary>Whether an archive may hold unused content. Only an OMT container can: the scan reads its gaps and free blocks.</summary>
    /// <param name="kind">The archive family its reader reported.</param>
    /// <returns>True for an OMT container.</returns>
    internal static bool MayHoldUnusedContent(ArchiveSourceKind kind) => kind == ArchiveSourceKind.Omt;

    /// <summary>Whether a folder may hold unused content: a file named <c>*.omt</c> sits in it at any depth.</summary>
    /// <param name="folder">The opened folder.</param>
    /// <param name="token">Cancellation observed before the walk starts.</param>
    /// <returns>True at the first such file; false for a folder without one or a folder that does not exist.</returns>
    /// <exception cref="ArgumentException">The folder is null or blank.</exception>
    /// <exception cref="OperationCanceledException">The token is already canceled.</exception>
    /// <remarks>
    ///     Goes by name and opens nothing; subfolders that cannot be read are passed over. A folder without such a file
    ///     costs a walk of its whole tree, so call this away from the window's thread.
    /// </remarks>
    internal static bool MayHoldUnusedContent(string folder, CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        token.ThrowIfCancellationRequested();
        if (!Directory.Exists(folder))
        {
            return false;
        }

        using var files = Directory.EnumerateFiles(folder, "*.omt", AnyDepth).GetEnumerator();
        return files.MoveNext();
    }
}
