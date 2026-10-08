// SPDX-License-Identifier: 0BSD
using System.Globalization;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Owns a recursive, bounded directory conversion snapshot and its exact OMT occurrence adapter.</summary>
/// <remarks>Discovery reads content prefixes and strict OMT directories, never complete model payloads or decoded scenes.
/// The caller must retire all conversion readers, caches and returned cleanup handles before disposing this owner.</remarks>
internal sealed class ModelDirectorySource : IAsyncDisposable
{
    private readonly FolderAssetSource _folder;
    private readonly CheckedModelConversionSource _source;
    private long _pathCharacters;
    private long _optionCharacters;

    /// <summary>Retains the new folder and its borrowed occurrence adapter until discovery and conversion retire.</summary>
    private ModelDirectorySource(FolderAssetSource folder)
    {
        _folder = folder;
        _source = new CheckedModelConversionSource(folder);
    }

    /// <summary>Gets the immutable discovered inputs, preserving directory-relative outputs and original source identities.</summary>
    internal IReadOnlyList<ModelInputItem> Inputs { get; private set; } = Array.Empty<ModelInputItem>();

    /// <summary>Captures every original file before output publication and expands strictly admitted OMT shapes by raw ordinal.</summary>
    /// <param name="input">An existing directory whose descendants form the conversion batch.</param>
    /// <param name="sourceRoot">An optional containing root for companion resolution, independent of output-relative layout.</param>
    /// <param name="readerOptions">Granny-specific choices attached only to content-recognized Granny inputs.</param>
    /// <param name="cancellationToken">Cancels enumeration, bounded probing, directory admission and snapshot construction.</param>
    /// <returns>A new owner with immutable inputs; no writer has run and no output directory has been created.</returns>
    /// <exception cref="DirectoryNotFoundException">The input or companion root does not exist.</exception>
    /// <exception cref="ArgumentException">The input escapes the companion root, options are invalid, or metadata exceeds Shared limits.</exception>
    /// <exception cref="IOException">A directory cannot be enumerated or traverses a linked descendant.</exception>
    /// <remarks>Malformed or inaccessible individual files remain ordinary candidates for per-item execution outcomes.
    /// Confirmed non-model files remain available as companions but are excluded from output planning. Unsupported or
    /// ambiguous model formats retain Shared's directory-discovery policy. A malformed OMT directory never yields
    /// invented shape ordinals or prevents valid sibling files from reaching execution.</remarks>
    internal static async ValueTask<ModelDirectorySource> OpenAsync(string input, string? sourceRoot,
        IReadOnlyDictionary<string, string>? readerOptions, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(input);
        var inputRoot = Path.GetFullPath(input);
        if (!Directory.Exists(inputRoot)) throw new DirectoryNotFoundException(inputRoot);
        if (sourceRoot is not null) ArgumentException.ThrowIfNullOrWhiteSpace(sourceRoot);
        var retainedRoot = sourceRoot is null ? inputRoot : Path.GetFullPath(sourceRoot);
        var prefix = AssetPath.Normalize(Path.GetRelativePath(retainedRoot, inputRoot));
        var options = CaptureOptions(readerOptions);
        var owner = new ModelDirectorySource(new FolderAssetSource(retainedRoot));
        try
        {
            var readers = ModelWorkflow.CreateReaders();
            var inputs = new List<ModelInputItem>();
            await foreach (var entry in owner._folder.EnumerateAsync(prefix, cancellationToken).ConfigureAwait(false))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var path = Path.GetFullPath(Path.Combine(retainedRoot,
                    entry.Reference.Path.Replace('/', Path.DirectorySeparatorChar)));
                var relative = AssetPath.Normalize(Path.GetRelativePath(inputRoot, path));
                var item = new ModelSourceItem(owner._source, entry);
                var selected = await ProbeAsync(item, readers, cancellationToken).ConfigureAwait(false);
                // Non-model companions must not reserve output names before the Shared executor probes retained inputs.
                if (selected?.Kind == ModelSourceSelectionKind.NotAModel) continue;
                if (selected?.Reader?.FormatId == "awt.omt" &&
                    await owner.TryExpandShapesAsync(inputs, item, inputRoot, relative, cancellationToken).ConfigureAwait(false))
                    continue;

                var mapped = ModelInputItem.DirectoryFile(item, inputRoot, relative);
                if (selected is { Matches.Count: 1 } && selected.Matches[0].FormatId is "awt.grn" or "awt.gr2")
                    mapped = mapped.WithReaderOptions(options);
                owner.Add(inputs, mapped);
            }
            cancellationToken.ThrowIfCancellationRequested();
            owner.Inputs = inputs.AsReadOnly();
            return owner;
        }
        catch
        {
            await owner.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Copies only the existing Granny option family before the first asynchronous discovery operation.</summary>
    /// <param name="readerOptions">The caller's previously validated option values.</param>
    /// <returns>A frozen dictionary; no later caller mutation can change a discovered item.</returns>
    /// <exception cref="ArgumentException">The option family or individual option text exceeds the existing contract.</exception>
    private static IReadOnlyDictionary<string, string> CaptureOptions(IReadOnlyDictionary<string, string>? readerOptions)
    {
        var result = ModelOptionBag.Copy(readerOptions);
        if (result.Keys.Any(static key => !GrannyModelSourceOptions.IsOption(key)))
            throw new ArgumentException("Directory conversion accepts only bounded Granny reader options.", nameof(readerOptions));
        return result;
    }

    /// <summary>Recognizes content without decoding it and leaves ordinary read failures for the shared per-item executor.</summary>
    /// <param name="item">The original loose occurrence beneath the retained folder.</param>
    /// <param name="readers">The unchanged AWE model reader registry.</param>
    /// <param name="cancellationToken">Cancels the bounded source probe.</param>
    /// <returns>The content selection, or null when an individual source could not be probed.</returns>
    private static async ValueTask<ModelSourceSelection?> ProbeAsync(ModelSourceItem item, ModelSourceRegistry readers,
        CancellationToken cancellationToken)
    {
        try
        {
            var candidate = await ModelSourceCandidate.CreateAsync(item, cancellationToken).ConfigureAwait(false);
            return readers.Probe(candidate, cancellationToken);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }
    }

    /// <summary>Expands a valid strict OMT directory while retaining its complete container stream for every selected shape.</summary>
    /// <param name="inputs">The bounded output snapshot being assembled.</param>
    /// <param name="item">The content-recognized original OMT container.</param>
    /// <param name="inputRoot">The selected directory defining relative output paths.</param>
    /// <param name="relative">The original container path relative to that selected directory.</param>
    /// <param name="cancellationToken">Cancels strict directory parsing and individual shape admission.</param>
    /// <returns>True when at least one exact shape was captured; false retains the original candidate and failure policy.</returns>
    private async ValueTask<bool> TryExpandShapesAsync(List<ModelInputItem> inputs, ModelSourceItem item,
        string inputRoot, string relative, CancellationToken cancellationToken)
    {
        OmtDirectory directory;
        try
        {
            await using var stream = await item.OpenReadAsync(cancellationToken).ConfigureAwait(false);
            directory = OmtFile.ReadStrict(stream, cancellationToken);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return false;
        }

        var expanded = false;
        foreach (var entry in directory.SourceEntries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry.Type != OmtFile.ShapeType) continue;
            var ordinal = entry.Ordinal.ToString(CultureInfo.InvariantCulture);
            var reference = new AssetReference(_source.Id, item.Reference.Path, "omt-shape:" + ordinal);
            var shape = new ModelSourceItem(_source, item.Entry with { Reference = reference });
            var extension = Path.GetExtension(relative);
            if (extension.Length == 0) extension = ".omt";
            var mapped = ModelInputItem.DirectoryFile(shape, inputRoot, relative)
                .WithReaderOptions(new Dictionary<string, string>(StringComparer.Ordinal) { [OmtModelSelection.OptionName] = ordinal })
                .WithOutputRelativePath(Path.ChangeExtension(relative, "shape-" + ordinal + extension));
            Add(inputs, mapped);
            _source.RegisterShape(reference);
            expanded = true;
        }
        return expanded;
    }

    /// <summary>Applies Shared's aggregate metadata budgets before retaining another input or registering its occurrence.</summary>
    /// <param name="inputs">The current bounded snapshot.</param>
    /// <param name="item">One immutable source and output mapping.</param>
    /// <exception cref="ArgumentException">The complete input count, path text or reader-option text budget would be exceeded.</exception>
    private void Add(List<ModelInputItem> inputs, ModelInputItem item)
    {
        var paths = (long)item.PhysicalInputPath.Length + item.RelativePath.Length +
            (item.InputDirectory?.Length ?? 0) + (item.OutputRelativePath?.Length ?? 0);
        RequireCapacity(inputs.Count, paths);
        long options = 0;
        foreach (var (key, value) in item.ReaderOptions) options += key.Length + (long)value.Length;
        if (_optionCharacters + options > ModelOutputRequest.MaximumReaderOptionCharacters)
            throw new ArgumentException("The model input snapshot exceeds its reader-option text budget.");
        _pathCharacters += paths;
        _optionCharacters += options;
        inputs.Add(item);
    }

    /// <summary>Rejects an oversized next candidate before retaining its metadata or registering an occurrence.</summary>
    /// <param name="count">The number of already admitted occurrences.</param>
    /// <param name="pathCharacters">The known lower bound or complete text cost of the next item.</param>
    /// <exception cref="ArgumentException">The input count or path-text budget is exhausted.</exception>
    private void RequireCapacity(int count, long pathCharacters)
    {
        if (count >= ModelOutputRequest.MaximumItems)
            throw new ArgumentException("The model input snapshot exceeds its item budget.");
        if (_pathCharacters + pathCharacters > ModelOutputRequest.MaximumPathCharacters)
            throw new ArgumentException("The model input snapshot exceeds its path-text budget.");
    }

    /// <summary>Retires the borrowed occurrence adapter before its owning folder after all reader work has drained.</summary>
    /// <returns>Completion after both owners reject further opens; admitted streams remain their callers' responsibility.</returns>
    public async ValueTask DisposeAsync()
    {
        await _source.DisposeAsync().ConfigureAwait(false);
        await _folder.DisposeAsync().ConfigureAwait(false);
    }
}
