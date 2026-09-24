// SPDX-License-Identifier: 0BSD
using System.Globalization;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Inspection;
using Slfx77.Multitool.Core.Models.Sources;
using Slfx77.Multitool.Media.Blender;
using Slfx77.Multitool.Media.Models;
using Slfx77.Multitool.Media.Processing.Models;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Composes AWE source adapters with Shared inspection, conversion, memory admission and output planning.</summary>
/// <remarks>GUI callers supply requests under existing source leases. File convenience methods own only a loose-folder
/// source for their invocation. Neither route passes through AWE's legacy export model or invokes a CLI command.</remarks>
public static class ModelWorkflow
{
    /// <summary>Registers the direct ASE 200 adapter; OMT and donor reconstruction are not advertised by this route.</summary>
    public static ModelSourceRegistry CreateReaders() => new([new AseModelSourceReader()]);

    /// <summary>Registers the actual Shared GLB and Blender implementations, with portable external-tool discovery.</summary>
    public static ModelWriterRegistry CreateWriters() => new([new ModelGlbWriter(), new ModelBlendWriter()]);

    /// <summary>Inspects an existing retained source without taking source or companion ownership.</summary>
    public static Task<ModelInfoResult> InfoAsync(ModelInfoRequest request, CancellationToken cancellationToken = default) =>
        new ModelInfoOperation(CreateReaders(), CreateWriters(), ModelProcessMemoryObserver.CreateGate())
            .ExecuteAsync(request, cancellationToken);

    /// <summary>Converts existing retained inputs through one shared registry and serial executable operation.</summary>
    public static Task<ModelConvertResult> ConvertAsync(ModelConvertRequest request, CancellationToken cancellationToken = default)
    {
        var writers = CreateWriters();
        return new ModelConvertOperation(new ModelOutputPlanner(CreateReaders(), writers), writers,
            ModelProcessMemoryObserver.CreateGate()).ExecuteAsync(request, cancellationToken);
    }

    /// <summary>Inspects one named loose file while retaining its containing folder and encoded companions.</summary>
    /// <param name="input">An existing file; directory and archive expansion are separate adapter work.</param>
    /// <param name="sourceMetersPerUnit">Optional explicit physical-scale assumption; absent inspection units remain unknown.</param>
    /// <param name="cancellationToken">Cancels probing, admission, reading and writer planning.</param>
    /// <returns>The Shared metadata and per-writer plan result, with original failures retained.</returns>
    public static async Task<ModelInfoResult> InfoAsync(string input, double? sourceMetersPerUnit,
        CancellationToken cancellationToken = default)
    {
        var path = GetInputPath(input);
        await using var source = new FolderAssetSource(Path.GetDirectoryName(path)!);
        var result = await InfoAsync(new ModelInfoRequest(FileItem(source, path), _ => new AseModelReadCache(),
            EstimateMemory, appOptions: Options(sourceMetersPerUnit)), cancellationToken).ConfigureAwait(false);
        await RetireAsync(result.UnretiredInput, result.UnretiredCache).ConfigureAwait(false);
        return result;
    }

    /// <summary>Converts one loose file with Shared skip, overwrite, exact destination and failure semantics.</summary>
    /// <param name="input">The named source file.</param>
    /// <param name="output">A destination file or directory interpreted by Shared.</param>
    /// <param name="format">The registered writer ID: glb or blend.</param>
    /// <param name="scale">A positive output multiplier after source meters-per-unit conversion.</param>
    /// <param name="overwrite">Whether the named output may replace an existing file.</param>
    /// <param name="sourceMetersPerUnit">The required explicit source-scale assumption for current ASE conversion.</param>
    /// <param name="cancellationToken">Cancels planning, reading, writing and bounded external execution.</param>
    /// <returns>Shared per-item results; successful outputs survive other item failures.</returns>
    public static async Task<ModelConvertResult> ConvertAsync(string input, string output, string format, double scale,
        bool overwrite, double? sourceMetersPerUnit, CancellationToken cancellationToken = default)
    {
        var path = GetInputPath(input);
        await using var source = new FolderAssetSource(Path.GetDirectoryName(path)!);
        var request = new ModelConvertRequest(new ModelOutputRequest([FileItem(source, path)], output,
            new ModelConvertOptions(format, scale, overwrite), cancellationToken: cancellationToken),
            _ => new AseModelReadCache(), EstimateMemory, appOptions: Options(sourceMetersPerUnit));
        var result = await ConvertAsync(request, cancellationToken).ConfigureAwait(false);
        foreach (var item in result.Items)
            await RetireAsync(item.UnretiredInput, item.UnretiredCache).ConfigureAwait(false);
        return result;
    }

    /// <summary>Preserves explicit input identity without enumerating unrelated files before the content probe.</summary>
    private static ModelInputItem FileItem(FolderAssetSource source, string path) => ModelInputItem.File(
        new ModelSourceItem(source, new AssetEntry(new AssetReference(source.Id, Path.GetFileName(path)),
            new FileInfo(path).Length, Provenance: path)), path);

    /// <summary>Rejects missing or non-file inputs before allocating a source owner.</summary>
    private static string GetInputPath(string input)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(input);
        var path = Path.GetFullPath(input);
        if (!File.Exists(path)) throw new FileNotFoundException("The model input must be an existing loose file.", path);
        return path;
    }

    /// <summary>Validates and serializes the explicit reader option independently of writer output scaling.</summary>
    private static IReadOnlyDictionary<string, string> Options(double? factor)
    {
        if (factor is null) return new Dictionary<string, string>();
        if (!double.IsFinite(factor.Value) || factor.Value <= 0)
            throw new ArgumentOutOfRangeException(nameof(factor), "Source meters per unit must be finite and positive.");
        return new Dictionary<string, string> { [AseModelUnits.OptionName] = factor.Value.ToString("R", CultureInfo.InvariantCulture) };
    }

    /// <summary>Accounts for bounded source text, expanded geometry, encoded companions and writer image working space.</summary>
    public static ModelMemoryEstimate EstimateMemory(ModelInputItem item) => new(
        item.Source.Entry.Length ?? AseModelSourceReader.MaximumSourceBytes,
        AseModelDocumentBuilder.MaximumGeometryBytes + 2L * AseModelReadCache.MaximumCompanionBytes + 512L * 1024 * 1024,
        "8x source size (64 MiB if unknown), 512 MiB retained geometry, 2x 128 MiB encoded companions, and 512 MiB writer image workspace; shared reserves apply.");

    /// <summary>Retries returned synchronous-reader resources before retiring the convenience method's folder source.</summary>
    /// <remarks>No background decoder work exists in the ASE reader. Shared results retain any original cleanup failure.</remarks>
    private static async ValueTask RetireAsync(Stream? input, IModelReadCacheScope? cache)
    {
        try { if (input is not null) await input.DisposeAsync().ConfigureAwait(false); }
        finally { if (cache is not null) await cache.DisposeAsync().ConfigureAwait(false); }
    }
}
