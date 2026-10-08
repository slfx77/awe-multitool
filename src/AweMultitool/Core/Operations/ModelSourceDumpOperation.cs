// SPDX-License-Identifier: 0BSD
using System.Runtime.ExceptionServices;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Inspection;
using Slfx77.Multitool.Core.Models.Inspection.Dump;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Core.Operations;

/// <summary>Streams original source JSON into Shared staging and reports only confirmed file publication.</summary>
internal sealed class ModelSourceDumpOperation : IExecutableOperation<ModelSourceDumpRequest, bool>
{
    private readonly Func<ModelDumpRequest, CancellationToken, Task<ModelDumpResult>> _dump;

    /// <summary>Uses the ordinary portable workflow, including its physical-memory admission policy.</summary>
    internal ModelSourceDumpOperation() => _dump = ModelWorkflow.DumpAsync;

    /// <summary>Uses the actual registered readers and serializer with an explicitly supplied memory observer.</summary>
    /// <param name="memory">The real Shared admission gate; tests may supply deterministic observations.</param>
    internal ModelSourceDumpOperation(ModelMemoryGate memory)
    {
        ArgumentNullException.ThrowIfNull(memory);
        _dump = new ModelDumpOperation(ModelWorkflow.CreateReaders(), memory).ExecuteAsync;
    }

    /// <summary>Publishes only complete successful JSON after source resources have retired.</summary>
    /// <param name="request">The captured source choices and destination under the caller's source lease.</param>
    /// <param name="cancellationToken">Cancels source preparation, serialization and prepublication work.</param>
    /// <returns>True only after the final file has been committed.</returns>
    /// <exception cref="IOException">The destination overlaps protected source files or publication fails.</exception>
    /// <exception cref="InvalidDataException">The source dump did not complete successfully.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was observed before publication.</exception>
    /// <remarks>Existing files in a folder source are protected as potential companions, regardless of suffix.
    /// Choose an external output folder when replacement is required. No whole JSON buffer is allocated.</remarks>
    public Task<bool> ExecuteAsync(ModelSourceDumpRequest request, CancellationToken cancellationToken = default) =>
        ExecuteAsync(request, null, cancellationToken);

    /// <summary>Publishes successful JSON while transferring failed reader cleanup to the existing source-export owner.</summary>
    /// <param name="request">The captured source and independent destination under the caller's retained source.</param>
    /// <param name="inputOwner">The owner already retained by the shared job, or null for the original caller-managed cleanup path.</param>
    /// <param name="cancellationToken">Cancels source preparation, serialization and prepublication work.</param>
    /// <returns>True only after complete JSON with no original execution or cleanup failure is published.</returns>
    /// <remarks>A cleanup failure still refuses publication even when subsequent owner retirement succeeds.</remarks>
    internal async Task<bool> ExecuteAsync(ModelSourceDumpRequest request, ModelExportInputOwner? inputOwner,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        ValidateDestination(request);
        await StagedStreamExport.WriteGeneratedAsync(request.OutputPath, async (output, token) =>
        {
            var result = await _dump(request.CreateDumpRequest(output, token), token).ConfigureAwait(false);
            inputOwner?.Capture(result);
            Exception? dumpFailure = null;
            try
            {
                token.ThrowIfCancellationRequested();
                if (result.Status == ModelInfoStatus.Canceled)
                    throw new OperationCanceledException(result.Reason ?? "Source JSON export was canceled.", token);
                if (!result.OutputComplete || result.ExitCode != 0)
                    throw new InvalidDataException($"Source JSON export did not complete ({result.Status}): " +
                        (result.Reason ?? result.CleanupFailure ?? "The JSON output is incomplete."));
            }
            catch (Exception failure)
            {
                dumpFailure = failure;
            }
            if (inputOwner is null)
            {
                try { await ModelWorkflow.RetireReturnedResourcesAsync(result).ConfigureAwait(false); }
                catch (Exception cleanupFailure)
                {
                    if (dumpFailure is null) throw;
                    throw new AggregateException("Source JSON export and input retirement both failed.", dumpFailure, cleanupFailure);
                }
            }
            if (dumpFailure is not null) ExceptionDispatchInfo.Capture(dumpFailure).Throw();
        }, request.Overwrite, () => ValidateDestination(request), cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Protects physical input identity and every existing potential companion before staging and publication.</summary>
    /// <param name="request">The borrowed source and normalized destination.</param>
    /// <remarks>Unknown source implementations cannot establish independent replacement ownership and therefore
    /// permit only unused destinations. Folder roots use their documented physical URI rather than display labels.</remarks>
    private static void ValidateDestination(ModelSourceDumpRequest request)
    {
        var output = ResolvePhysicalPath(request.OutputPath, rejectLinks: true);
        var input = ResolvePhysicalPath(request.Input.PhysicalInputPath, rejectLinks: false);
        if (ModelPathPolicy.Comparer.Equals(output, input))
            throw new IOException("Source JSON export cannot replace the original model or its source container.");
        if (!File.Exists(output)) return;
        if (request.Input.Source.Source is not FolderAssetSource source)
            throw new IOException("Source JSON export cannot verify that an existing destination is independent of this source. " +
                "Choose an unused output filename.");

        var root = ResolvePhysicalPath(new Uri(source.Id).LocalPath, rejectLinks: false);
        var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        if (ModelPathPolicy.Comparer.Equals(output, root) ||
            (output.Length >= prefix.Length && ModelPathPolicy.Comparer.Equals(output[..prefix.Length], prefix)))
            throw new IOException("Existing files in the retained source folder are protected as possible model companions. " +
                "Choose an external output folder to replace an existing JSON file.");
    }

    /// <summary>Resolves linked source ancestors and refuses linked output ancestors so aliases cannot bypass protection.</summary>
    /// <param name="path">The physical source or destination path.</param>
    /// <param name="rejectLinks">Whether any existing linked component must refuse output publication.</param>
    /// <returns>A normalized path with existing source links resolved.</returns>
    private static string ResolvePhysicalPath(string path, bool rejectLinks)
    {
        var full = ModelPathPolicy.NormalizeAbsolute(path);
        var current = Path.GetPathRoot(full)!;
        foreach (var segment in full[current.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            if (!File.Exists(current) && !Directory.Exists(current)) continue;
            var attributes = File.GetAttributes(current);
            if ((attributes & FileAttributes.ReparsePoint) == 0) continue;
            if (rejectLinks) throw new IOException("Source JSON output cannot follow filesystem links.");
            FileSystemInfo entry = (attributes & FileAttributes.Directory) != 0
                ? new DirectoryInfo(current) : new FileInfo(current);
            current = entry.ResolveLinkTarget(returnFinalTarget: true)?.FullName ??
                throw new IOException("The source filesystem link could not be resolved.");
        }
        return ModelPathPolicy.NormalizeAbsolute(current);
    }
}
