// SPDX-License-Identifier: 0BSD
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Retains one explicitly named loose model and its declared companion folder for a CLI operation.</summary>
/// <remarks>This owner is only for standalone file workflows. GUI callers keep their existing browser source lease.</remarks>
internal sealed class ModelFileSource : IAsyncDisposable
{
    /// <summary>Transfers the newly created folder owner and its already validated single-file mapping.</summary>
    private ModelFileSource(FolderAssetSource source, ModelInputItem input)
    { Source = source; Input = input; }

    /// <summary>The folder owner retained until readers, writers and returned cleanup handles retire.</summary>
    internal FolderAssetSource Source { get; }
    /// <summary>The original physical input and its identity relative to the declared source root.</summary>
    internal ModelInputItem Input { get; }

    /// <summary>Opens one named model beneath an explicit root, or its containing folder when no root is supplied.</summary>
    /// <param name="input">The existing loose file; resolving the root does not change a relative input's meaning.</param>
    /// <param name="sourceRoot">Optional existing companion root containing the input. No common ancestor is inferred.</param>
    /// <param name="cancellationToken">Cancels before metadata access and before ownership is returned.</param>
    /// <returns>A new folder owner without reading or enumerating any payload.</returns>
    /// <exception cref="ArgumentException">The root is blank or the model lies outside it.</exception>
    /// <exception cref="FileNotFoundException">The named input does not exist or is not a loose file.</exception>
    /// <exception cref="DirectoryNotFoundException">The declared root does not exist.</exception>
    internal static async ValueTask<ModelFileSource> OpenAsync(string input, string? sourceRoot,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = GetInputPath(input);
        if (sourceRoot is not null) ArgumentException.ThrowIfNullOrWhiteSpace(sourceRoot);
        var root = sourceRoot is null ? Path.GetDirectoryName(path)! : Path.GetFullPath(sourceRoot);
        var source = new FolderAssetSource(root);
        try
        {
            var item = CreateInput(source, root, path);
            cancellationToken.ThrowIfCancellationRequested();
            return new ModelFileSource(source, item);
        }
        catch
        {
            await source.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Maps a file under a borrowed source without taking its ownership or changing named-output layout.</summary>
    /// <param name="source">The caller's existing source, retained through processing.</param>
    /// <param name="physicalRoot">Its declared physical folder root.</param>
    /// <param name="path">The existing selected model inside that root.</param>
    /// <returns>Source-relative identity and the unchanged physical collision identity and output basename.</returns>
    internal static ModelInputItem CreateInput(IAssetSource source, string physicalRoot, string path)
    {
        ArgumentNullException.ThrowIfNull(source);
        var full = GetInputPath(path);
        var relative = AssetPath.Normalize(Path.GetRelativePath(Path.GetFullPath(physicalRoot), full));
        return ModelInputItem.File(new ModelSourceItem(source, new AssetEntry(new AssetReference(source.Id, relative),
            new FileInfo(full).Length, Provenance: full)), full);
    }

    /// <summary>Rejects missing and non-file inputs before allocating a source owner.</summary>
    private static string GetInputPath(string input)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(input);
        var path = Path.GetFullPath(input);
        if (!File.Exists(path)) throw new FileNotFoundException("The model input must be an existing loose file.", path);
        return path;
    }

    /// <summary>Retires only this operation's folder after the caller has drained its borrowed streams and cache.</summary>
    public ValueTask DisposeAsync() => Source.DisposeAsync();
}
