using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Gen4;
using AweMultitool.Core.Formats.Script;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool.Core.Browsing;

/// <summary>Discovers entity scripts, line tables and Gen4 text independently of application rows or viewers.</summary>
public static class ScriptBrowserCatalog
{
    private static readonly string[] TableExtensions = [".sb2", ".sb3", ".sd2", ".sbt"];

    /// <summary>Describes the existing entity, script-table and dialogue-table categories for shared browser controls.</summary>
    /// <param name="levelCount">Number of retained entity-script levels, without reparsing their sources.</param>
    /// <param name="tableKinds">Kinds of the retained table occurrences, including duplicate filenames.</param>
    /// <returns>All three categories with unfiltered counts, retaining zero-count options across source changes.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The level count is negative.</exception>
    /// <exception cref="ArgumentNullException">The table sequence is null.</exception>
    public static IReadOnlyList<BrowserTypeFilterOption> CreateTypeFilterOptions(int levelCount, IEnumerable<ScriptTableKind> tableKinds)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(levelCount);
        ArgumentNullException.ThrowIfNull(tableKinds);
        long scripts = 0;
        long dialogue = 0;
        foreach (var kind in tableKinds)
        {
            if (kind == ScriptTableKind.Dialogue) dialogue++;
            else scripts++;
        }
        return
        [
            new("Levels", "Scripts.FilterLevels", levelCount),
            new(nameof(ScriptTableKind.Script), "Scripts.FilterTables", scripts),
            new(nameof(ScriptTableKind.Dialogue), "Scripts.FilterDialogue", dialogue)
        ];
    }

    /// <summary>Reads each supported line table once, retaining its decoded content and the hash of those exact bytes.</summary>
    /// <param name="root">The opened directory used by the existing entity and table discovery policies.</param>
    /// <param name="cancellationToken">Cancellation observed before discovery, between files and throughout table reads.</param>
    /// <returns>The existing entity and line-table order, with decoded Gen4 text in stable original-path order.</returns>
    /// <exception cref="ArgumentNullException">The root is null.</exception>
    /// <exception cref="OperationCanceledException">The source lifetime ends before the complete catalog is returned.</exception>
    /// <remarks>Pattern order and directory occurrence order break equal-filename ties exactly as before.
    /// Inaccessible directories are ignored by existing table discovery; invalid, unreadable or inaccessible table files are skipped.
    /// Gen4 discovery retains expected errors separately and closes all text streams before returning.</remarks>
    public static ScriptBrowserCatalogResult Scan(string root, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(root);
        cancellationToken.ThrowIfCancellationRequested();
        var catalog = GamScriptCatalog.Load(root, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var tables = new List<ScriptTableSource>();
        var tableCandidates = 0;
        var unreadableTables = 0;
        foreach (var file in TableFiles(root, cancellationToken)
                     .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            tableCandidates++;
            try
            {
                using var source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read,
                    bufferSize: 4096, FileOptions.SequentialScan);
                var result = ScriptTableFile.ReadWithHash(source, Path.GetFileName(file), cancellationToken);
                tables.Add(new ScriptTableSource(file, result.Table, result.Sha256));
            }
            catch (InvalidDataException)
            {
                // Preserve the browser's skip policy for unrecognized candidates, including save files.
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                unreadableTables++;
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        var textFiles = new List<Gen4TextSource>();
        var textFailures = new List<Gen4TextFailure>();
        var plainDialogue = new List<ScriptTableSource>();
        var textCandidates = ReadGen4Text(root, textFiles, textFailures, plainDialogue, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return new ScriptBrowserCatalogResult(catalog, tables, textFiles, textFailures)
        {
            FilesExamined = catalog.Levels.Count + catalog.Failures.Count + tableCandidates + textCandidates,
            UnreadableTableFiles = unreadableTables,
            PlainTextDialogue = plainDialogue.AsReadOnly()
        };
    }

    /// <summary>Reads script and dialogue tables from the exact archive entries without creating loose files.</summary>
    /// <param name="archive">The open archive source. The caller retains the source until all entry streams are closed.</param>
    /// <param name="cancellationToken">Cancels before opening the next occurrence and throughout table decoding.</param>
    /// <returns>Decoded tables and their original hashes and archive member identities.</returns>
    public static async Task<ScriptBrowserCatalogResult> ScanArchiveAsync(IArchiveAssetSource archive,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(archive);
        cancellationToken.ThrowIfCancellationRequested();
        var tables = new List<ScriptTableSource>();
        var plainDialogue = new List<ScriptTableSource>();
        var candidates = 0;
        var unreadable = 0;
        foreach (var entry in archive.Catalog)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = entry.OriginalPath;
            var name = Path.GetFileName(path.Replace('\\', '/'));
            var plainText = name.Equals("dialogue.txt", StringComparison.OrdinalIgnoreCase);
            if (!plainText && !TableExtensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase))
                continue;

            candidates++;
            if (!entry.CanRead)
            {
                unreadable++;
                continue;
            }

            try
            {
                await using var stream = await archive.OpenReadAsync(entry.Reference, cancellationToken).ConfigureAwait(false);
                if (plainText)
                {
                    if (PlainDialogueTable.TryRead(stream, name, cancellationToken) is { } dialogue)
                        plainDialogue.Add(new ScriptTableSource(path, dialogue.Table, dialogue.Sha256) { ArchiveEntry = entry.Reference });
                }
                else
                {
                    var result = ScriptTableFile.ReadWithHash(stream, name, cancellationToken);
                    tables.Add(new ScriptTableSource(path, result.Table, result.Sha256) { ArchiveEntry = entry.Reference });
                }
            }
            catch (InvalidDataException)
            {
                // Cabinets can contain save or prose files with the same extensions.
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                unreadable++;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new ScriptBrowserCatalogResult(GamScriptCatalog.Empty, tables.AsReadOnly())
        {
            FilesExamined = candidates,
            UnreadableTableFiles = unreadable,
            PlainTextDialogue = plainDialogue.AsReadOnly()
        };
    }

    /// <summary>Reads each Gen4 candidate once, preserving parser classification and retiring its stream before publication.</summary>
    /// <param name="root">The existing source root used by the established Gen4 catalog.</param>
    /// <param name="files">Receives every definition and only recognized, nonempty scripts in stable path order.</param>
    /// <param name="failures">Receives expected enumeration and per-file read failures with source paths.</param>
    /// <param name="plainDialogue">Receives original headed dialogue files separately from command scripts.</param>
    /// <param name="cancellationToken">Cancellation during enumeration and streamed parsing; never converted into a failure row.</param>
    /// <returns>The number of files examined, including non-script text and empty files.</returns>
    private static int ReadGen4Text(string root, List<Gen4TextSource> files, List<Gen4TextFailure> failures,
        List<ScriptTableSource> plainDialogue, CancellationToken cancellationToken)
    {
        var definitions = DiscoverGen4Text(root, definitions: true, failures, cancellationToken);
        var scripts = DiscoverGen4Text(root, definitions: false, failures, cancellationToken);
        foreach (var path in definitions.Concat(scripts).Order(StringComparer.OrdinalIgnoreCase).ThenBy(path => path, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                    bufferSize: 4096, FileOptions.SequentialScan);
                if (string.Equals(Path.GetExtension(path), ".def", StringComparison.OrdinalIgnoreCase))
                    files.Add(new Gen4TextSource(path, DefFile.Parse(source, Path.GetFileName(path), cancellationToken)));
                else
                {
                    if (string.Equals(Path.GetFileName(path), "dialogue.txt", StringComparison.OrdinalIgnoreCase))
                    {
                        if (PlainDialogueTable.TryRead(source, Path.GetFileName(path), cancellationToken) is { } dialogue)
                        {
                            plainDialogue.Add(new ScriptTableSource(path, dialogue.Table, dialogue.Sha256));
                            continue;
                        }
                        source.Position = 0;
                    }
                    var script = Gen4ScriptFile.Parse(source, Path.GetFileName(path), cancellationToken);
                    if (!script.IsEmpty && script.IsRecognizedScript) files.Add(new Gen4TextSource(path, script));
                }
            }
            catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                failures.Add(new Gen4TextFailure(path, exception.Message));
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        return definitions.Count + scripts.Count;
    }

    /// <summary>Keeps an inaccessible Gen4 tree from discarding successfully discovered entity and table results.</summary>
    /// <param name="root">The original root recorded if candidate enumeration fails.</param>
    /// <param name="definitions">Whether to use definition or script extension discovery.</param>
    /// <param name="failures">Receives an expected discovery failure; canceled discovery still propagates.</param>
    /// <param name="cancellationToken">The source lifetime forwarded to the existing Gen4 catalog.</param>
    /// <returns>The established candidate paths, or an empty list after a recorded enumeration failure.</returns>
    private static IReadOnlyList<string> DiscoverGen4Text(string root, bool definitions, List<Gen4TextFailure> failures,
        CancellationToken cancellationToken)
    {
        try
        {
            return definitions ? Gen4Catalog.Defs(root, cancellationToken) : Gen4Catalog.Scripts(root, cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            failures.Add(new Gen4TextFailure(root, exception.Message));
            return [];
        }
    }

    /// <summary>Enumerates supported files in the original pattern order without allocating a directory array per extension.</summary>
    /// <param name="root">The existing script discovery root.</param>
    /// <param name="cancellationToken">Cancellation checked between patterns and every discovered occurrence.</param>
    /// <returns>Original paths in pattern and directory enumeration order, before the stable filename sort.</returns>
    private static IEnumerable<string> TableFiles(string root, CancellationToken cancellationToken)
    {
        var enumeration = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            MatchCasing = MatchCasing.CaseInsensitive
        };
        foreach (var extension in TableExtensions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var file in Directory.EnumerateFiles(root, "*" + extension, enumeration))
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return file;
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
    }
}
