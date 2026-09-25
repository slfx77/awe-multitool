// SPDX-License-Identifier: 0BSD
using System.Globalization;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Scene;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Inspection;

namespace AweMultitool.Core.Presentation.Scenes;

/// <summary>Shows authored chapter references and maps only uniquely resolved rows to original scene occurrences.</summary>
/// <remarks>Resolution is a browser-navigation policy, not an engine load-order model. For an authored relative path,
/// the nearest chapter-directory ancestor within the selected root that contains an exact catalog match wins.
/// If none matches, the complete authored path may match a unique segment-boundary suffix anywhere in the catalog.
/// A matching scope with duplicate candidates remains ambiguous; basename-only guesses never replace authored directories.
/// All comparisons use ordinal case-insensitive source conventions and both slash styles. No filesystem is accessed.</remarks>
internal sealed class ChapterPresentation
{
    private const string Prefix = "Scenes.Chapter.";
    private static readonly object Granularity = new();
    private readonly Dictionary<ChapterSource, (int Offset, IReadOnlyList<ChapterSceneResolution> Rows)> _chapters =
        new(ReferenceEqualityComparer.Instance);
    private readonly SceneEntry?[] _occurrences;

    /// <summary>Snapshots chapter-row navigation against the already scanned scene catalog for one source generation.</summary>
    /// <param name="chapters">Original chapter occurrences in accepted source order.</param>
    /// <param name="scenes">Original scene occurrences; duplicate paths remain independently counted candidates.</param>
    /// <param name="root">The selected source root used only for lexical catalog containment.</param>
    /// <param name="sourceIdentity">The current browser source marker.</param>
    /// <param name="generation">The current nonnegative source generation.</param>
    /// <param name="cancellationToken">Cancels indexing and resolution before publication.</param>
    /// <exception cref="ArgumentException">A source is null, a chapter object is repeated, or the root is malformed.</exception>
    /// <exception cref="OperationCanceledException">The current source lifetime is canceled.</exception>
    /// <remarks>Storage is O(scenes + chapter rows). Ancestor lookup uses an indexed catalog; unmatched rows may scan
    /// the catalog once for full-path suffix candidates. Existing chapter parsing bounds each file's authored row count.
    /// Catalog entries outside the root are excluded, and unsafe chapter reference paths are displayed without links.</remarks>
    internal ChapterPresentation(IReadOnlyList<ChapterSource> chapters, IReadOnlyList<SceneEntry> scenes,
        string root, object sourceIdentity, long generation, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chapters);
        ArgumentNullException.ThrowIfNull(scenes);
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(sourceIdentity);
        ArgumentOutOfRangeException.ThrowIfNegative(generation);
        cancellationToken.ThrowIfCancellationRequested();
        var normalizedRoot = NormalizeCatalogPath(root) ?? throw new ArgumentException("The catalog root is malformed.", nameof(root));
        var indexed = new Dictionary<string, List<SceneEntry>>(StringComparer.OrdinalIgnoreCase);
        foreach (var scene in scenes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (scene is null) throw new ArgumentException("The scene catalog cannot contain null occurrences.", nameof(scenes));
            if (RelativeCatalogPath(normalizedRoot, scene.Path) is not { Length: > 0 } relative) continue;
            if (!indexed.TryGetValue(relative, out var candidates))
            {
                candidates = [];
                indexed.Add(relative, candidates);
            }
            candidates.Add(scene);
        }
        var occurrences = new List<SceneEntry?>();
        foreach (var chapter in chapters)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (chapter is null) throw new ArgumentException("The chapter catalog cannot contain null occurrences.", nameof(chapters));
            var offset = occurrences.Count;
            occurrences.Add(null);
            var rows = new List<ChapterSceneResolution>(chapter.Chapter.Scenes.Count);
            var relative = RelativeCatalogPath(normalizedRoot, chapter.Path);
            var directory = relative is null ? null : DirectoryOf(relative);
            foreach (var entry in chapter.Chapter.Scenes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var resolution = Resolve(entry, directory, indexed, cancellationToken);
                rows.Add(resolution);
                occurrences.Add(resolution.Scene);
            }
            _chapters.Add(chapter, (offset, rows.AsReadOnly()));
        }
        cancellationToken.ThrowIfCancellationRequested();
        _occurrences = occurrences.ToArray();
        Domain = new InspectionDomain(sourceIdentity, generation, new object(), this, Granularity, _occurrences.Length);
    }

    /// <summary>The exact current source and chapter-row occurrence mapping used by all navigation targets.</summary>
    internal InspectionDomain Domain { get; }

    /// <summary>Lists every original row in order, including start markers and explicit missing, ambiguous or invalid references.</summary>
    /// <param name="chapter">The exact accepted chapter occurrence.</param>
    /// <returns>A bounded detail document whose resolved links retain distinct authored-row identities.</returns>
    /// <exception cref="ArgumentException">The chapter does not belong to this accepted mapping.</exception>
    internal StructuredDocument File(ChapterSource chapter)
    {
        ArgumentNullException.ThrowIfNull(chapter);
        if (!_chapters.TryGetValue(chapter, out var source))
            throw new ArgumentException("The chapter does not belong to this presentation.", nameof(chapter));
        return new StructuredDocument(Domain, DocumentText.Raw(chapter.Chapter.Name),
            new InspectionTarget(Domain, source.Offset), caption: DocumentText.Resource(Prefix + "Caption"),
            facts:
            [
                Row("SourcePath", chapter.Path), Row("Entries", Number(source.Rows.Count)),
                Row("Starts", Number(source.Rows.Count(static row => row.Entry.IsStart)))
            ], links: source.Rows.Select((row, index) => Reference(row, index, source.Offset)),
            note: DocumentText.Resource(Prefix + "ResolutionNote"));
    }

    /// <summary>Resolves a clicked chapter row only while its exact inspection domain remains current.</summary>
    /// <param name="target">The selected authored-row occurrence.</param>
    /// <param name="scene">The unique original catalog scene, or null on failure.</param>
    /// <returns>False for stale domains, chapter summaries and unresolved rows; true for an exact resolved scene.</returns>
    internal bool TryResolveScene(InspectionTarget target, out SceneEntry? scene)
    {
        ArgumentNullException.ThrowIfNull(target);
        scene = null;
        if (!ReferenceEquals(target.Domain, Domain)) return false;
        scene = _occurrences[target.OccurrenceIndex];
        return scene is not null;
    }

    /// <summary>Creates one ordered localized reference while retaining raw paths and original parsed indices.</summary>
    /// <param name="row">The retained original row and resolution.</param>
    /// <param name="index">The zero-based original chapter row.</param>
    /// <param name="offset">The chapter summary's domain ordinal.</param>
    /// <returns>A navigable reference only when resolution identified one exact scene occurrence.</returns>
    private DocumentReference Reference(ChapterSceneResolution row, int index, int offset)
    {
        DocumentText state;
        if (row.Scene is { } scene) state = DocumentText.Resource(Prefix + "Resolved", DocumentText.Raw(scene.Path));
        else if (row.StateKey == "Ambiguous") state = DocumentText.Resource(Prefix + "Ambiguous", Number(row.MatchCount));
        else state = DocumentText.Resource(Prefix + row.StateKey);
        return new DocumentReference(DocumentText.Resource(Prefix + "Entry", Number(index),
            row.Entry.IsStart ? DocumentText.Resource(Prefix + "StartSuffix") : DocumentText.Raw(""),
            DocumentText.Raw(row.Entry.Path), state), row.Scene is null ? null : new InspectionTarget(Domain, offset + index + 1));
    }

    /// <summary>Finds the nearest exact ancestor match, then only a unique complete authored-path suffix.</summary>
    /// <param name="entry">The original authored chapter reference.</param>
    /// <param name="directory">The chapter directory relative to the root, or null for a foreign source.</param>
    /// <param name="scenes">Root-contained scene paths, including duplicate candidate occurrences.</param>
    /// <param name="token">Cancels ancestor and fallback scans.</param>
    /// <returns>An explicit unique, missing, ambiguous or invalid-path result.</returns>
    private static ChapterSceneResolution Resolve(ChapterScene entry, string? directory,
        Dictionary<string, List<SceneEntry>> scenes, CancellationToken token)
    {
        if (NormalizeAuthoredPath(entry.Path) is not { } authored) return new(entry, null, "InvalidPath", 0);
        if (directory is null) return new(entry, null, "OutsideRoot", 0);
        var ancestor = directory;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var candidate = ancestor.Length == 0 ? authored : ancestor + "/" + authored;
            if (scenes.TryGetValue(candidate, out var matches))
                return new(entry, matches.Count == 1 ? matches[0] : null, matches.Count == 1 ? "Resolved" : "Ambiguous", matches.Count);
            if (ancestor.Length == 0) break;
            ancestor = DirectoryOf(ancestor);
        }
        SceneEntry? selected = null;
        var count = 0;
        foreach (var pair in scenes)
        {
            token.ThrowIfCancellationRequested();
            if (!pair.Key.Equals(authored, StringComparison.OrdinalIgnoreCase) &&
                !pair.Key.EndsWith("/" + authored, StringComparison.OrdinalIgnoreCase)) continue;
            count = checked(count + pair.Value.Count);
            if (count == 1) selected = pair.Value[0];
        }
        return new(entry, count == 1 ? selected : null, count switch { 0 => "Missing", 1 => "Resolved", _ => "Ambiguous" }, count);
    }

    /// <summary>Normalizes an authored relative path without permitting roots, drives, traversal or control characters.</summary>
    /// <param name="path">The original path with either slash style.</param>
    /// <returns>Canonical slash-separated components, or null for an unsafe or empty reference.</returns>
    private static string? NormalizeAuthoredPath(string path)
    {
        if (path.Length == 0 || path[0] is '/' or '\\' || path.Contains(':') || path.Any(char.IsControl)) return null;
        var parts = path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Any(static part => part == "..")) return null;
        var normalized = string.Join('/', parts.Where(static part => part != "."));
        return normalized.Length == 0 ? null : normalized;
    }

    /// <summary>Normalizes catalog metadata lexically and rejects traversal without querying platform path or filesystem APIs.</summary>
    /// <param name="path">The caller-supplied catalog path, potentially rooted in Windows or POSIX conventions.</param>
    /// <returns>Canonical separator spelling, or null for an empty or malformed path.</returns>
    private static string? NormalizeCatalogPath(string path)
    {
        if (string.IsNullOrEmpty(path) || path.Any(char.IsControl)) return null;
        var slashes = path.Replace('\\', '/');
        var prefix = "";
        if (slashes.StartsWith("//", StringComparison.Ordinal)) prefix = "//";
        else if (slashes.StartsWith('/')) prefix = "/";
        var parts = slashes.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Any(static part => part == "..")) return null;
        var normalized = prefix + string.Join('/', parts.Where(static part => part != "."));
        return normalized.Length == 0 ? null : normalized;
    }

    /// <summary>Finds a path below the lexical root using component boundaries rather than an unsafe string-prefix match.</summary>
    /// <param name="root">The normalized selected root.</param>
    /// <param name="path">The original catalog metadata path.</param>
    /// <returns>The normalized root-relative path, or null when outside the selected root.</returns>
    private static string? RelativeCatalogPath(string root, string path)
    {
        var normalized = NormalizeCatalogPath(path);
        if (normalized is null) return null;
        if (normalized.Equals(root, StringComparison.OrdinalIgnoreCase)) return "";
        var prefix = root.EndsWith('/') ? root : root + "/";
        return normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? normalized[prefix.Length..] : null;
    }

    /// <summary>Removes the final slash-separated component from an already normalized relative path.</summary>
    /// <param name="path">The normalized root-relative path.</param>
    /// <returns>The parent directory, or an empty string for the selected root.</returns>
    private static string DirectoryOf(string path)
    {
        var separator = path.LastIndexOf('/');
        return separator < 0 ? "" : path[..separator];
    }

    /// <summary>Pairs a localized summary label with invariant source text.</summary>
    /// <param name="key">The caption suffix.</param>
    /// <param name="value">The exact path or invariant count.</param>
    /// <returns>An immutable shared detail row.</returns>
    private static DocumentProperty Row(string key, string value) => new(DocumentText.Resource(Prefix + key), DocumentText.Raw(value));

    /// <summary>Formats original indices and candidate counts without changing machine identity with display language.</summary>
    /// <param name="value">The original integer value.</param>
    /// <returns>Invariant decimal digits.</returns>
    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
