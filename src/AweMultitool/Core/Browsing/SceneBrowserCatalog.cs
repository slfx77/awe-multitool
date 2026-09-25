// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Scene;

namespace AweMultitool.Core.Browsing;

/// <summary>Combines existing scene discovery with independently streamed chapter metadata for native browsing.</summary>
public static class SceneBrowserCatalog
{
    /// <summary>Discovers scenes unchanged and reads each chapter once, closing its file before returning the catalog.</summary>
    /// <param name="root">The existing install or workspace root used for scene and chapter discovery.</param>
    /// <param name="cancellationToken">Cancellation during discovery and chapter parsing, never converted into a failure row.</param>
    /// <returns>The original scenes, successfully decoded chapter occurrences and expected chapter failures.</returns>
    /// <exception cref="ArgumentNullException">The root is null.</exception>
    /// <exception cref="OperationCanceledException">The source lifetime ends before a complete result is published.</exception>
    public static SceneBrowserCatalogResult Scan(string root, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(root);
        cancellationToken.ThrowIfCancellationRequested();
        var scenes = SceneCatalog.Scan(root, cancellationToken);
        var chapters = new List<ChapterSource>();
        var failures = new List<ChapterReadFailure>();
        foreach (var path in ChapterFiles(root, failures, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                    bufferSize: 4096, FileOptions.SequentialScan);
                chapters.Add(new ChapterSource(path, ChapterIndex.Parse(input, Path.GetFileName(path), cancellationToken)));
            }
            catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                failures.Add(new ChapterReadFailure(path, error.Message));
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        return new SceneBrowserCatalogResult(scenes, chapters, failures);
    }

    /// <summary>Retains already discovered scenes if a later chapter enumeration encounters an expected filesystem failure.</summary>
    /// <param name="root">The original root recorded when enumeration fails.</param>
    /// <param name="failures">Receives expected discovery failures rather than fabricated chapter entries.</param>
    /// <param name="cancellationToken">The source lifetime forwarded to the existing candidate policy.</param>
    /// <returns>Original chapter candidate paths or no paths after a recorded enumeration failure.</returns>
    private static IReadOnlyList<string> ChapterFiles(string root, List<ChapterReadFailure> failures,
        CancellationToken cancellationToken)
    {
        try { return SceneCatalog.ScanChapters(root, cancellationToken); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            failures.Add(new ChapterReadFailure(root, error.Message));
            return [];
        }
    }
}
