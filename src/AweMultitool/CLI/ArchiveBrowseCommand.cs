using AweMultitool.Core.Localization;
using Slfx77.Multitool.Core.Localization;
using System.CommandLine;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Core.Workflows;

namespace AweMultitool.CLI;

/// <summary>Catalogs loose files or archive records and exports explicitly selected original payloads as structured JSON.</summary>
public static class ArchiveBrowseCommand
{
    private static readonly IStringCatalog Strings = AppStrings.Create();

    /// <summary>Registers exact record selection; the existing archive extraction verb is unchanged.</summary>
    public static Command Create()
    {
        var input = new Argument<string>("input") { Description = Strings.GetString("Cli.ArchiveBrowse.Input.Description") };
        var entries = new Option<string[]>("--entry") { Description = Strings.GetString("Cli.ArchiveBrowse.Entries.Description"), AllowMultipleArgumentsPerToken = true };
        var output = new Option<string?>("-o", "--output") { Description = Strings.GetString("Cli.ArchiveBrowse.Output.Description") };
        var command = new Command("archive-browse", Strings.GetString("Cli.ArchiveBrowse.Description"));
        command.Aliases.Add("asset-browse");
        command.Arguments.Add(input);
        command.Options.Add(entries);
        command.Options.Add(output);
        command.SetAction((parse, token) => ExecuteAsync(parse.GetValue(input)!, parse.GetValue(entries) ?? [],
            parse.GetValue(output), Console.Out, Console.Error, token));
        return command;
    }

    /// <summary>Validates all requested identities before writes and reports each export failure independently.</summary>
    /// <param name="input">The folder, archive, disc image or CUE path used to open one directly owned source.</param>
    /// <param name="identities">Exact record identities; duplicates select once and catalog order determines export order.</param>
    /// <param name="output">The captured export root, or null to report only the selected catalog.</param>
    /// <param name="standardOutput">Receives the unchanged catalog/export JSON after the complete batch.</param>
    /// <param name="standardError">Receives selection-validation and whole-operation failure messages.</param>
    /// <param name="cancellationToken">The command lifetime; cancellation retains committed files and suppresses partial JSON.</param>
    /// <returns>Zero on success, one on export or source failure, two on invalid selection, or 130 on requested cancellation.</returns>
    internal static Task<int> ExecuteAsync(string input, IReadOnlyList<string> identities, string? output,
        TextWriter standardOutput, TextWriter standardError, CancellationToken cancellationToken) =>
        ExecuteAsync(input, identities, output, standardOutput, standardError, cancellationToken,
            static (path, token) => Directory.Exists(path)
                ? new FolderAssetSource(path) : ArchiveAssetSources.Open(path, token));

    /// <summary>Owns one opened source through the action and explicitly retires failed inputs before releasing it.</summary>
    /// <param name="input">The unchanged source path supplied to the captured source factory.</param>
    /// <param name="identities">Exact identities, deduplicated and exported in catalog order.</param>
    /// <param name="output">The export root, or null for catalog-only inspection.</param>
    /// <param name="standardOutput">Receives the complete existing JSON, including recoverable per-item errors.</param>
    /// <param name="standardError">Receives ordinary source, selection and command failures.</param>
    /// <param name="cancellationToken">The command lifetime; requested cancellation suppresses partial JSON.</param>
    /// <param name="openSource">Transfers one source to the existing retained workflow, without reopening it.</param>
    /// <returns>The unchanged success, failure, invalid-selection or requested-cancellation exit code.</returns>
    /// <exception cref="IOException">Input retirement still fails after the action drains. The existing export marker
    /// retains the same complete source-last owner for an in-process caller's explicit retry.</exception>
    internal static async Task<int> ExecuteAsync(string input, IReadOnlyList<string> identities, string? output,
        TextWriter standardOutput, TextWriter standardError, CancellationToken cancellationToken,
        Func<string, CancellationToken, IAssetSource> openSource)
    {
        ArgumentNullException.ThrowIfNull(openSource);
        if (output is not null && identities.Count == 0)
        {
            await standardError.WriteLineAsync(Strings.GetString("Cli.ArchiveBrowse.OutputRequiresOneOrMoreExplicitEntry"));
            return 2;
        }
        IAssetSource? source = null;
        Exception? operationFailure = null;
        var exitCode = 0;
        var workflow = RetainedWorkflowOperation.CreateBatchProjected(StagedStreamExport.GetInputRetirement,
            static () => { }, failure => operationFailure = failure, static () => { },
            new RetainedWorkflowOperationMessages("No archive export action is active.", "The archive export action has drained.",
                "Archive export input preparation failed.", "Archive export and source cleanup failed.",
                "Archive export cleanup reporting failed.", "Archive export input retry failed.", "Archive export retirement failed."));
        try
        {
            await workflow.RunAsync(() =>
            {
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    source = openSource(input, cancellationToken);
                    return MediaInputLease.Own(source);
                }
                catch (Exception failure)
                {
                    operationFailure = failure;
                    throw;
                }
            }, async () =>
            {
                // Capture before the item operation can move to a worker or normalize a cancellation.
                var captureInputFailure = workflow.CaptureInputFailure();
                try
                {
                    var catalog = source is IArchiveAssetSource archive
                        ? AssetBrowserCatalog.FromArchive(archive)
                        : await AssetBrowserCatalog.CreateFolderAsync((FolderAssetSource)source!, cancellationToken);
                    var requested = identities.ToHashSet(StringComparer.Ordinal);
                    var rows = catalog.Catalog.Where(entry => requested.Count == 0 || requested.Contains(entry.Reference.Path)).ToArray();
                    if (requested.Count > 0 && rows.Length != requested.Count)
                    {
                        await standardError.WriteLineAsync(source switch
                        {
                            FolderAssetSource => Strings.GetString("Cli.ArchiveBrowse.AtLeastOneEntryIdentityIsAbsent"),
                            IArchiveAssetSource { Kind: ArchiveSourceKind.InstallShield } => Strings.GetString("Cli.ArchiveBrowse.AtLeastOneEntryIdentityIsAbsent2"),
                            IArchiveAssetSource { Kind: ArchiveSourceKind.DiscImage } => Strings.GetString("Cli.ArchiveBrowse.AtLeastOneEntryIdentityIsAbsent3"),
                            _ => Strings.GetString("Cli.ArchiveBrowse.AtLeastOneEntryIdentityIsAbsent4")
                        });
                        exitCode = 2;
                        return;
                    }
                    var json = ToJson(catalog, rows);
                    var exports = new JsonArray();
                    var failed = false;
                    if (output is not null)
                    {
                        var request = new SequentialOperationRequest<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>>(
                            rows.Select(entry => new ArchiveExportItemRequest(catalog, entry.Reference, output)
                            {
                                CaptureInputFailure = captureInputFailure
                            }));
                        var results = await AweOperations.ExportOriginalBatchAsync(request, cancellationToken);
                        foreach (var item in results)
                        {
                            if (item.Result.Value is { } result)
                            {
                                exports.Add(new JsonObject
                                {
                                    ["id"] = result.Identity,
                                    ["path"] = result.OutputPath,
                                    ["bytes"] = result.Length,
                                    ["sha256"] = result.Sha256,
                                    ["error"] = null
                                });
                            }
                            else
                            {
                                failed = true;
                                exports.Add(new JsonObject
                                {
                                    ["id"] = item.Input.Reference.Path,
                                    ["error"] = item.Result.Failure!.Message
                                });
                            }
                        }
                    }
                    cancellationToken.ThrowIfCancellationRequested();
                    json["exports"] = exports;
                    await standardOutput.WriteLineAsync(json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                    exitCode = failed ? 1 : 0;
                }
                catch (Exception failure)
                {
                    // The live workflow may normalize cancellation; retain its original object for CLI policy.
                    operationFailure = failure;
                    throw;
                }
            });
        }
        catch (Exception failure)
        {
            operationFailure = failure;
        }

        // Retry only after the complete action drains. Never immediately retry a failed item close in its catch.
        try
        {
            await workflow.DisposeAsync();
        }
        catch (Exception cleanupFailure)
        {
            var causes = operationFailure is null || ReferenceEquals(operationFailure, cleanupFailure)
                ? cleanupFailure : new AggregateException("Archive export and input retirement failed.", operationFailure, cleanupFailure);
            var retained = new IOException("Archive export inputs could not be retired; their source remains retained.", causes);
            // An ordinary exception's InnerException is diagnostic, not a second graph visited by the export projector.
            retained.Data[StagedStreamExport.InputRetirementDataKey] = workflow;
            throw retained;
        }

        try
        {
            if (operationFailure is not null)
            {
                ExceptionDispatchInfo.Capture(operationFailure).Throw();
            }
            return exitCode;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return 130; }
        catch (Exception ex) when (IsOrdinaryCommandFailure(ex))
        {
            await standardError.WriteLineAsync(ex.Message);
            return 1;
        }
    }

    /// <summary>Keeps independently settled ordinary action and source-release failures on the existing exit-one path.</summary>
    /// <param name="failure">The completed action failure after all retained input cleanup succeeds.</param>
    /// <returns>True only for an existing ordinary category or a nonempty aggregate containing solely those categories.</returns>
    /// <remarks>Cancellation, disposed-source and programming faults are not recoverable through this predicate.
    /// Persistent cleanup is thrown before this mapping and always retains its complete retry owner.</remarks>
    private static bool IsOrdinaryCommandFailure(Exception failure)
    {
        if (failure is AggregateException aggregate)
        {
            var causes = aggregate.Flatten().InnerExceptions;
            return causes.Count > 0 && causes.All(IsOrdinaryCommandFailure);
        }
        return failure is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException;
    }

    /// <summary>Reports current folder metadata without inventing archive storage fields or payload-hash guarantees.</summary>
    /// <param name="catalog">The complete non-owning catalog whose source remains alive through command completion.</param>
    /// <param name="entries">The selected original rows in catalog order.</param>
    /// <returns>The folder schema, or the unchanged archive schema for the original source family.</returns>
    private static JsonObject ToJson(AssetBrowserCatalog catalog, IReadOnlyList<ArchiveCatalogEntry> entries)
    {
        if (catalog.Source is IArchiveAssetSource archive) return ToJson(archive, entries);
        var rows = new JsonArray();
        foreach (var entry in entries)
            rows.Add(new JsonObject
            {
                ["id"] = entry.Reference.Path,
                ["index"] = entry.Index,
                ["originalPath"] = entry.OriginalPath,
                ["bytes"] = entry.Length,
                ["exportPath"] = entry.ExportPath,
                ["conflictingPath"] = entry.HasConflictingPath
            });
        return new JsonObject
        {
            ["schemaVersion"] = 1,
            ["format"] = "folder",
            ["sourcePath"] = catalog.SourcePath,
            ["sourceId"] = catalog.Source.Id,
            ["catalogSha256"] = catalog.CatalogFingerprint,
            ["catalogHashScope"] = AssetBrowserCatalog.FolderCatalogFingerprintScope,
            ["totalEntries"] = catalog.Catalog.Count,
            ["entries"] = rows,
            ["capabilities"] = new JsonObject
            {
                ["catalog"] = true,
                ["selectedRawExport"] = true,
                ["streamedRawExport"] = true,
                ["nestedArchiveBrowsing"] = false,
                ["cancellation"] = "During catalog traversal, entry reads and output copying."
            }
        };
    }

    /// <summary>Uses primitive JSON nodes so trimmed portable publishing preserves all record metadata.</summary>
    internal static JsonObject ToJson(IArchiveAssetSource source, IReadOnlyList<ArchiveCatalogEntry> entries)
    {
        var rows = new JsonArray();
        foreach (var entry in entries)
        {
            var row = new JsonObject
            {
                ["id"] = entry.Reference.Path,
                ["index"] = entry.Index,
                ["originalPath"] = entry.OriginalPath,
                ["bytes"] = entry.Length,
                ["storedBytes"] = entry.StoredLength,
                ["volume"] = entry.Volume,
                ["offset"] = entry.Offset,
                ["compressed"] = entry.IsCompressed,
                ["exportPath"] = entry.ExportPath,
                ["conflictingPath"] = entry.HasConflictingPath,
                ["withinReadLimit"] = entry.CanRead
            };
            if (entry.OmtEntry is { } omt)
            {
                row["chunkType"] = omt.Type;
                row["chunkId"] = omt.Id;
                row["rawName"] = omt.Name;
                row["typeOrdinal"] = omt.TypeOrdinal;
                row["indexWithinType"] = omt.IndexWithinType;
                row.Remove("volume");
            }
            if (entry.DiscSector is { } sector)
            {
                row["sector"] = sector;
                row.Remove("volume");
                row.Remove("offset");
            }
            rows.Add(row);
        }
        var result = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["sourceId"] = source.Id,
            ["headerPath"] = source.SourcePath,
            ["headerSha256"] = source.CatalogFingerprint,
            ["majorVersion"] = source.FormatVersion,
            ["totalEntries"] = source.Catalog.Count,
            ["entries"] = rows,
            ["capabilities"] = new JsonObject
            {
                ["catalog"] = true,
                ["selectedRawExport"] = true,
                ["maximumEntryBytes"] = ArchiveCatalogEntry.MaximumEntryBytes,
                ["nestedArchiveBrowsing"] = false,
                ["spanningPayloads"] = false,
                ["obfuscatedPayloads"] = false,
                ["nativeCompanionPreviews"] = false,
                ["cancellation"] = "Before and after each bounded native decode, and during output copying."
            }
        };
        if (source.Kind == ArchiveSourceKind.Omt)
        {
            result.Remove("headerPath");
            result.Remove("headerSha256");
            result.Remove("majorVersion");
            result["sourcePath"] = source.SourcePath;
            result["catalogSha256"] = source.CatalogFingerprint;
            result["formatVersion"] = source.FormatVersion;
            result["format"] = "omt";
        }
        else if (source is DiscImageAssetSource disc)
        {
            result.Remove("headerPath");
            result.Remove("headerSha256");
            result.Remove("majorVersion");
            result["sourcePath"] = disc.SourcePath;
            result["imagePath"] = disc.ImagePath;
            result["catalogSha256"] = disc.CatalogFingerprint;
            result["catalogHashScope"] = DiscImageAssetSource.CatalogFingerprintScope;
            result["formatVersion"] = null;
            result["format"] = "iso9660";
            result["capabilities"]!["cancellation"] = "During catalog traversal, entry reads and output copying.";
        }
        return result;
    }
}
