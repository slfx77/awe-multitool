// SPDX-License-Identifier: 0BSD
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Owns a recursive, bounded directory conversion snapshot and its exact OMT occurrence adapter.</summary>
/// <remarks>Discovery reads content prefixes and strict OMT directories, never complete decoded scenes.
/// The caller must retire all conversion readers, caches and returned cleanup handles before disposing this owner.</remarks>
internal sealed class ModelDirectorySource : IAsyncDisposable
{
    private readonly FolderAssetSource _folder;
    private readonly CheckedModelConversionSource _source;

    /// <summary>Retains the new folder and its borrowed occurrence adapter until discovery and conversion retire.</summary>
    private ModelDirectorySource(FolderAssetSource folder)
    {
        _folder = folder;
        _source = new CheckedModelConversionSource(folder);
    }

    /// <summary>Gets the immutable discovered inputs, preserving directory-relative outputs and original source identities.</summary>
    internal IReadOnlyList<ModelInputItem> Inputs { get; private set; } = Array.Empty<ModelInputItem>();

    /// <summary>Captures every original file before publication and expands strict OMT shapes by raw ordinal.</summary>
    /// <param name="input">An existing directory whose descendants form the conversion batch.</param>
    /// <param name="sourceRoot">An optional containing companion root, independent of output-relative layout.</param>
    /// <param name="readerOptions">Granny-specific choices attached only to content-recognized Granny inputs.</param>
    /// <param name="cancellationToken">Cancels enumeration, probing, directory admission and snapshot construction.</param>
    /// <returns>A new owner with immutable inputs; no writer has run and no output directory has been created.</returns>
    /// <exception cref="DirectoryNotFoundException">The input or companion root does not exist.</exception>
    /// <exception cref="ArgumentException">The input escapes the companion root, options are invalid, or metadata exceeds Shared limits.</exception>
    /// <exception cref="IOException">A directory cannot be enumerated or traverses a linked descendant.</exception>
    /// <remarks>Malformed or inaccessible individual files remain candidates for per-item outcomes. Confirmed
    /// non-model companions do not reserve outputs. Unsupported and ambiguous models retain discovery policy.</remarks>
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
        var discovery = new ModelInputDiscovery(ModelInputDiscovery.CaptureOptions(readerOptions));
        var owner = new ModelDirectorySource(new FolderAssetSource(retainedRoot));
        try
        {
            await foreach (var entry in owner._folder.EnumerateAsync(prefix, cancellationToken).ConfigureAwait(false))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var path = Path.GetFullPath(Path.Combine(retainedRoot,
                    entry.Reference.Path.Replace('/', Path.DirectorySeparatorChar)));
                var relative = AssetPath.Normalize(Path.GetRelativePath(inputRoot, path));
                var item = new ModelSourceItem(owner._source, entry);
                await discovery.CaptureAsync(ModelInputItem.DirectoryFile(item, inputRoot, relative),
                    owner._source, cancellationToken).ConfigureAwait(false);
            }
            cancellationToken.ThrowIfCancellationRequested();
            owner.Inputs = discovery.Complete();
            return owner;
        }
        catch
        {
            await owner.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Retires the borrowed occurrence adapter before its owning folder after all reader work has drained.</summary>
    /// <returns>Completion after both owners reject further opens; admitted streams remain their callers' responsibility.</returns>
    public async ValueTask DisposeAsync()
    {
        await _source.DisposeAsync().ConfigureAwait(false);
        await _folder.DisposeAsync().ConfigureAwait(false);
    }
}
