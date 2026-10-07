using System.CommandLine;
using System.Text.Json;
using System.Text.Json.Nodes;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.CLI;

/// <summary>Catalogs loose files or archive records and exports explicitly selected original payloads as structured JSON.</summary>
public static class ArchiveBrowseCommand
{
    /// <summary>Registers exact record selection; the existing archive extraction verb is unchanged.</summary>
    public static Command Create()
    {
        var input = new Argument<string>("input") { Description = "Folder, InstallShield DATA1.HDR/DATA1.CAB (versions 5 and 7), OMT version 2 container, or ISO9660 disc image (.iso/.bin/.img/.cue)" };
        var entries = new Option<string[]>("--entry") { Description = "Exact record identity from the catalog; repeat for multiple records", AllowMultipleArgumentsPerToken = true };
        var output = new Option<string?>("-o", "--output") { Description = "Export selected originals below this directory; existing files are refused" };
        var command = new Command("archive-browse", "Browse folder files, cabinet, OMT or disc image records and export explicit identities as JSON");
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
    internal static async Task<int> ExecuteAsync(string input, IReadOnlyList<string> identities, string? output,
        TextWriter standardOutput, TextWriter standardError, CancellationToken cancellationToken)
    {
        if (output is not null && identities.Count == 0)
        {
            await standardError.WriteLineAsync("--output requires one or more explicit --entry identities from the catalog.");
            return 2;
        }
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            await using IAssetSource source = Directory.Exists(input)
                ? new FolderAssetSource(input) : ArchiveAssetSources.Open(input, cancellationToken);
            var catalog = source is IArchiveAssetSource archive
                ? AssetBrowserCatalog.FromArchive(archive)
                : await AssetBrowserCatalog.CreateFolderAsync((FolderAssetSource)source, cancellationToken);
            var requested = identities.ToHashSet(StringComparer.Ordinal);
            var rows = catalog.Catalog.Where(entry => requested.Count == 0 || requested.Contains(entry.Reference.Path)).ToArray();
            if (requested.Count > 0 && rows.Length != requested.Count)
            {
                await standardError.WriteLineAsync(source switch
                {
                    FolderAssetSource => "At least one --entry identity is absent from this folder. Use exact relative-path identifiers from the catalog.",
                    IArchiveAssetSource { Kind: ArchiveSourceKind.InstallShield } => "At least one --entry identity is absent from this cabinet. Use exact records/00000000 identifiers.",
                    IArchiveAssetSource { Kind: ArchiveSourceKind.DiscImage } => "At least one --entry identity is absent from this disc image. Use exact records/00000000 identifiers.",
                    _ => "At least one --entry identity is absent from this OMT. Use exact records/00000000 identifiers."
                });
                return 2;
            }
            var json = ToJson(catalog, rows);
            var exports = new JsonArray();
            var failed = false;
            if (output is not null)
            {
                var request = new SequentialOperationRequest<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>>(
                    rows.Select(entry => new ArchiveExportItemRequest(catalog, entry.Reference, output)));
                var results = await AweOperations.ExportOriginalBatchAsync(request, cancellationToken);
                foreach (var item in results)
                {
                    if (item.Result.Value is { } result)
                    {
                        exports.Add(new JsonObject { ["id"] = result.Identity, ["path"] = result.OutputPath,
                            ["bytes"] = result.Length, ["sha256"] = result.Sha256, ["error"] = null });
                    }
                    else
                    {
                        failed = true;
                        exports.Add(new JsonObject { ["id"] = item.Input.Reference.Path,
                            ["error"] = item.Result.Failure!.Message });
                    }
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            json["exports"] = exports;
            await standardOutput.WriteLineAsync(json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            return failed ? 1 : 0;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return 130; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            await standardError.WriteLineAsync(ex.Message);
            return 1;
        }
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
                ["id"] = entry.Reference.Path, ["index"] = entry.Index, ["originalPath"] = entry.OriginalPath,
                ["bytes"] = entry.Length, ["exportPath"] = entry.ExportPath,
                ["conflictingPath"] = entry.HasConflictingPath
            });
        return new JsonObject
        {
            ["schemaVersion"] = 1, ["format"] = "folder", ["sourcePath"] = catalog.SourcePath,
            ["sourceId"] = catalog.Source.Id, ["catalogSha256"] = catalog.CatalogFingerprint,
            ["catalogHashScope"] = AssetBrowserCatalog.FolderCatalogFingerprintScope,
            ["totalEntries"] = catalog.Catalog.Count, ["entries"] = rows,
            ["capabilities"] = new JsonObject
            {
                ["catalog"] = true, ["selectedRawExport"] = true, ["streamedRawExport"] = true,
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
                ["id"] = entry.Reference.Path, ["index"] = entry.Index, ["originalPath"] = entry.OriginalPath,
                ["bytes"] = entry.Length, ["storedBytes"] = entry.StoredLength, ["volume"] = entry.Volume,
                ["offset"] = entry.Offset, ["compressed"] = entry.IsCompressed, ["exportPath"] = entry.ExportPath,
                ["conflictingPath"] = entry.HasConflictingPath, ["withinReadLimit"] = entry.CanRead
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
            ["schemaVersion"] = 1, ["sourceId"] = source.Id, ["headerPath"] = source.SourcePath,
            ["headerSha256"] = source.CatalogFingerprint, ["majorVersion"] = source.FormatVersion,
            ["totalEntries"] = source.Catalog.Count, ["entries"] = rows,
            ["capabilities"] = new JsonObject
            {
                ["catalog"] = true, ["selectedRawExport"] = true, ["maximumEntryBytes"] = ArchiveCatalogEntry.MaximumEntryBytes,
                ["nestedArchiveBrowsing"] = false, ["spanningPayloads"] = false, ["obfuscatedPayloads"] = false,
                ["nativeCompanionPreviews"] = false, ["cancellation"] = "Before and after each bounded native decode, and during output copying."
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
