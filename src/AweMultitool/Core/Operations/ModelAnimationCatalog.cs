// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Core.Operations;

/// <summary>Retains inspected Granny file identities for explicit Models animation browsing without opening payloads.</summary>
/// <remarks>Generation comes from the existing source scan, not filenames. Candidates make no clip or compatibility claim.
/// Construction owns O(N + P) metadata and takes O(N + P) time for N files and P path characters; search is O(P)
/// with O(limit) result storage. This object borrows no streams or source owners.</remarks>
internal sealed class ModelAnimationCatalog
{
    private readonly Candidate[] _candidates;

    /// <summary>Copies the current scan's original order under the existing source-catalog metadata limits.</summary>
    /// <param name="root">The physical root retained by the folder browser.</param>
    /// <param name="files">Exact inspected paths and their content-detected Granny generation, including animation-only files.</param>
    /// <param name="cancellationToken">Cancels metadata traversal before publication.</param>
    /// <exception cref="ArgumentException">A path is empty or escapes the retained source.</exception>
    /// <exception cref="NotSupportedException">The existing catalog entry or path budget is exceeded.</exception>
    internal ModelAnimationCatalog(string root, IEnumerable<(string Path, bool IsGranny2)> files,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(files);
        cancellationToken.ThrowIfCancellationRequested();
        var fullRoot = Path.GetFullPath(root);
        var candidates = new List<Candidate>();
        long characters = 0;
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ArgumentException.ThrowIfNullOrWhiteSpace(file.Path);
            var fullPath = Path.GetFullPath(file.Path);
            var relative = AssetPath.Normalize(Path.GetRelativePath(fullRoot, fullPath));
            if (relative.Length == 0)
            {
                throw new ArgumentException("An animation candidate must identify a file inside its source.", nameof(files));
            }
            characters += relative.Length;
            if (candidates.Count == AssetBrowserCatalog.MaximumFolderEntries ||
                characters > AssetBrowserCatalog.MaximumFolderPathCharacters)
            {
                throw new NotSupportedException("The animation catalog exceeds the source metadata budget.");
            }
            candidates.Add(new Candidate(candidates.Count, fullPath, relative, file.IsGranny2));
        }
        cancellationToken.ThrowIfCancellationRequested();
        _candidates = candidates.ToArray();
    }

    /// <summary>Returns bounded, original-order same-generation candidates; typing never selects a clip.</summary>
    /// <param name="isGranny2">The selected model's inspected generation.</param>
    /// <param name="query">Case-insensitive substring of the source-relative path.</param>
    /// <param name="limit">Maximum result count, from one through the existing suggestion limit of 256.</param>
    /// <param name="cancellationToken">Cancels even an empty catalog search.</param>
    /// <returns>Immutable exact candidate objects owned by this catalog.</returns>
    internal IReadOnlyList<Candidate> Find(bool isGranny2, string query, int limit = 50,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, 256);
        cancellationToken.ThrowIfCancellationRequested();
        var matches = new List<Candidate>(limit);
        foreach (var candidate in _candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (candidate.IsGranny2 != isGranny2 ||
                !candidate.RelativePath.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            matches.Add(candidate);
            if (matches.Count == limit)
            {
                break;
            }
        }
        return matches.AsReadOnly();
    }

    /// <summary>Captures only an exact current-catalog, same-generation choice in O(1) time and space.</summary>
    /// <param name="candidate">An actual suggestion; typed paths and another source's objects grant no authority.</param>
    /// <param name="isGranny2">The selected model's inspected generation.</param>
    /// <returns>The original physical path consumed by existing preparation, export and cache identities.</returns>
    /// <exception cref="ArgumentException">The suggestion belongs to another catalog or Granny generation.</exception>
    internal string CapturePath(Candidate candidate, bool isGranny2)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        if ((uint)candidate.Index >= (uint)_candidates.Length ||
            !ReferenceEquals(_candidates[candidate.Index], candidate) || candidate.IsGranny2 != isGranny2)
        {
            throw new ArgumentException("The animation choice is not a current same-generation candidate.", nameof(candidate));
        }
        return candidate.Path;
    }

    /// <summary>An immutable inspected file occurrence; presence in the browser does not prove animation compatibility.</summary>
    internal sealed class Candidate
    {
        /// <summary>Captures one catalog-owned identity and its concise native suggestion caption.</summary>
        /// <param name="index">Original catalog ordinal.</param><param name="path">Exact full physical path.</param>
        /// <param name="relativePath">Validated authored relative path.</param><param name="isGranny2">Inspected generation.</param>
        internal Candidate(int index, string path, string relativePath, bool isGranny2)
        {
            Index = index;
            Path = path;
            RelativePath = relativePath;
            IsGranny2 = isGranny2;
            var separator = relativePath.LastIndexOf('/');
            DisplayName = separator < 0 ? relativePath : relativePath[(separator + 1)..] + " — " + relativePath[..separator];
        }

        /// <summary>The exact ordinal used only with reference identity to reject obsolete suggestions.</summary>
        internal int Index { get; }
        /// <summary>The original physical source path, never a renamed export path.</summary>
        internal string Path { get; }
        /// <summary>The source-relative path searched without reading the file.</summary>
        internal string RelativePath { get; }
        /// <summary>The content-detected Granny generation.</summary>
        internal bool IsGranny2 { get; }
        /// <summary>The filename and parent path displayed by the native suggestion list.</summary>
        public string DisplayName { get; }
    }
}
