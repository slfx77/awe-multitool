// SPDX-License-Identifier: 0BSD
using System.Runtime.ExceptionServices;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;
using Slfx77.Multitool.Media.Processing.Models;

namespace AweMultitool.Core.CommandLine;

/// <summary>Runs a selected outfit or source-qualified initial appearance through source-last input retirement.</summary>
/// <remarks>Only the path entry point admits loose files. The capture continuation must await every renderer and
/// deferred consumer before returning. The existing preview owns revision checks and authored appearance selection.</remarks>
internal static class BfbbModelCapture
{
    /// <summary>Locates the existing BFBB profile's installation boundary without admitting its source contents.</summary>
    /// <param name="input">The physical model path, resolved from the current directory.</param>
    /// <param name="sourceRoot">The profile's installation folder on success, or empty otherwise.</param>
    /// <returns>Whether the measured model path is a candidate for retained-source evidence checks.</returns>
    internal static bool TryGetDefaultSourceRoot(string input, out string sourceRoot)
    {
        sourceRoot = string.Empty;
        try
        {
            var fullPath = Path.GetFullPath(input);
            var volume = Path.GetPathRoot(fullPath)!;
            var relative = Path.GetRelativePath(volume, fullPath).Replace('\\', '/');
            if (!Gr2ModelIdleBinding.TryGetSourceEvidence(relative, out var executable, out _, out var profile) ||
                profile.Identity != Gr2ModelIdleBinding.BfbbProfile) return false;
            sourceRoot = Path.GetDirectoryName(Path.Combine(volume, executable.Replace('/', Path.DirectorySeparatorChar)))!;
            return true;
        }
        catch (Exception failure) when (failure is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>Checks the catalog path against the existing profile before scheduling any source evidence reads.</summary>
    /// <param name="path">The original canonical source-relative model path.</param>
    /// <returns>Whether source-qualified BFBB appearance discovery applies to this candidate.</returns>
    private static bool IsDefaultCandidate(string path) =>
        Gr2ModelIdleBinding.TryGetSourceEvidence(path, out _, out _, out var profile) &&
        profile.Identity == Gr2ModelIdleBinding.BfbbProfile;

    /// <summary>Rejects options a loose-folder capture cannot represent before opening or decoding inputs.</summary>
    /// <param name="input">The explicitly selected model path; its extension is only preliminary admission.</param>
    /// <param name="readerOptions">The original bounded source-relative reader choices.</param>
    /// <returns>An actionable failure, or null when the registered reader may validate the actual source bytes.</returns>
    internal static string? ValidateSelection(string input, IReadOnlyDictionary<string, string> readerOptions)
    {
        ArgumentNullException.ThrowIfNull(readerOptions);
        if (readerOptions.ContainsKey(GrannyModelSourceOptions.BfbbOutfitOccurrenceOption))
        {
            return "--bfbb-outfit-occurrence is not supported by loose-folder capture; select a loose source path without an occurrence token.";
        }
        if (!readerOptions.TryGetValue(GrannyModelSourceOptions.BfbbOutfitSourceOption, out var outfit))
        {
            return IsDefaultCandidate(input) || TryGetDefaultSourceRoot(input, out _) ? null
                : "--bfbb-outfit-source requires a nonblank retained source path or companion name.";
        }
        if (string.IsNullOrWhiteSpace(outfit))
        {
            return "--bfbb-outfit-source requires a nonblank retained source path or companion name.";
        }
        if (!Path.GetExtension(input).Equals(".gr2", StringComparison.OrdinalIgnoreCase))
        {
            return "--bfbb-outfit-source requires a Granny 2 .gr2 model.";
        }
        try
        {
            if (AssetPath.Normalize(outfit).Length == 0)
            {
                return "--bfbb-outfit-source must identify a file inside the retained source.";
            }
        }
        catch (ArgumentException failure) { return "Invalid --bfbb-outfit-source: " + failure.Message; }
        return null;
    }

    /// <summary>Opens the existing declared folder source and retains it until preparation and capture have drained.</summary>
    /// <param name="input">One existing loose Granny 2 model, resolved from the current directory.</param>
    /// <param name="sourceRoot">The explicit companion boundary, or null for the measured installation or ordinary model folder.</param>
    /// <param name="readerOptions">Captured outfit and animation choices inside that same source boundary.</param>
    /// <param name="capture">The complete native render/output/retirement continuation over owned prepared geometry.</param>
    /// <param name="cancellationToken">Cancels admission, catalog reads, preparation and rendering, but not retirement.</param>
    /// <returns>The unchanged capture exit result after successful ordered source retirement.</returns>
    /// <exception cref="ArgumentException">The source, format or occurrence is not representable by loose capture.</exception>
    /// <exception cref="ModelSourceRetirementException">Cleanup failed; its owner and original failure remain reachable for retry.</exception>
    internal static async Task<int> RunAsync(string input, string? sourceRoot,
        IReadOnlyDictionary<string, string> readerOptions,
        Func<ModelPreviewPreparation, CancellationToken, Task<int>> capture, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(capture);
        cancellationToken.ThrowIfCancellationRequested();
        var options = ModelOptionBag.Copy(readerOptions);
        if (ValidateSelection(input, options) is { } error) { throw new ArgumentException(error, nameof(readerOptions)); }
        if (sourceRoot is null && TryGetDefaultSourceRoot(input, out var installation)) sourceRoot = installation;
        var file = await ModelFileSource.OpenAsync(input, sourceRoot, cancellationToken).ConfigureAwait(false);
        var owner = new ModelExportInputOwner(file);
        AssetBrowserCatalog catalog;
        try
        {
            catalog = await AssetBrowserCatalog.CreateFolderAsync(file.Source, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            await RetireAsync(owner, failure).ConfigureAwait(false);
            throw;
        }
        return await RunOwnedAsync(catalog, file.Input.Source.Reference, owner, options, capture, null, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Uses the actual preview operation while keeping its reader lifetime ahead of the supplied original source owner.</summary>
    /// <param name="catalog">The original caller-retained catalog; no new BrowserSession or source is created.</param>
    /// <param name="reference">The exact model occurrence represented by that catalog.</param>
    /// <param name="owner">Transfers ordered retirement responsibility for the existing source prerequisites.</param>
    /// <param name="readerOptions">Choices copied before the first payload read or capture callback.</param>
    /// <param name="capture">The complete native consumer; source prerequisites remain live until it finishes or throws.</param>
    /// <param name="memoryGate">Optional existing preview gate for deterministic admission checks; production uses the registered platform gate.</param>
    /// <param name="cancellationToken">The preparation/render token; ordered retirement is uncanceled.</param>
    /// <returns>The capture result after reader/cache and original source retirement.</returns>
    /// <exception cref="ModelSourceRetirementException">The exact remaining owner is retained for explicit cleanup retry.</exception>
    internal static async Task<int> RunOwnedAsync(AssetBrowserCatalog catalog, AssetReference reference,
        ModelExportInputOwner owner, IReadOnlyDictionary<string, string> readerOptions,
        Func<ModelPreviewPreparation, CancellationToken, Task<int>> capture, ModelMemoryGate? memoryGate,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(capture);
        var lifetime = new ModelReadLifetime();
        Exception? executionFailure = null;
        IAsyncDisposable? renderRetirement = null;
        var result = 1;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var options = ModelOptionBag.Copy(readerOptions);
            var path = catalog.GetEntry(reference).OriginalPath;
            if (ValidateSelection(path, options) is { } error) { throw new ArgumentException(error, nameof(readerOptions)); }
            var request = new ArchiveModelPreviewRequest(catalog, reference, readerOptions: options, readLifetime: lifetime);
            ModelPreviewPreparation prepared;
            if (IsDefaultCandidate(path))
            {
                var artwork = await new ArchiveModelThumbnailOperation(memoryGate).ExecuteAsync(request, cancellationToken).ConfigureAwait(false);
                prepared = artwork.Model;
            }
            else
            {
                prepared = memoryGate is null
                    ? await AweOperations.PrepareArchiveModelPreviewAsync(request, cancellationToken).ConfigureAwait(false)
                    : await new ArchiveModelPreviewOperation(memoryGate).ExecuteAsync(request, cancellationToken).ConfigureAwait(false);
            }
            cancellationToken.ThrowIfCancellationRequested();
            result = await capture(prepared, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch (Exception failure)
        {
            executionFailure = failure;
            if (failure is ModelSourceRetirementException retirement) { renderRetirement = retirement.RetainedInputOwner; }
        }
        finally
        {
            var resources = new List<IAsyncDisposable>(3);
            if (renderRetirement is not null) { resources.Add(renderRetirement); }
            if (lifetime.UnretiredInput is { } input) { resources.Add(input); }
            if (lifetime.UnretiredCache is { } cache) { resources.Add(cache); }
            try { owner.CaptureReturnedResources(resources); }
            catch (Exception failure)
            {
                executionFailure = executionFailure is null ? failure
                    : new AggregateException("Native outfit capture and input ownership failed.", executionFailure, failure);
            }
        }
        await RetireAsync(owner, executionFailure).ConfigureAwait(false);
        if (executionFailure is not null) { ExceptionDispatchInfo.Capture(executionFailure).Throw(); }
        return result;
    }

    /// <summary>Visits existing source-last cleanup once and retains failures without losing the processing cause.</summary>
    /// <param name="owner">The exact input owner, never replaced by a new source or lease.</param>
    /// <param name="executionFailure">The original preparation, cancellation or render failure, if any.</param>
    /// <returns>Completion after every dependency retires; callers rethrow their original processing result afterward.</returns>
    private static async Task RetireAsync(ModelExportInputOwner owner, Exception? executionFailure)
    {
        try { await owner.DisposeAsync().ConfigureAwait(false); }
        catch (Exception cleanupFailure)
        {
            throw new ModelSourceRetirementException("Native outfit capture inputs could not be retired.",
                owner, cleanupFailure, executionFailure);
        }
    }
}
