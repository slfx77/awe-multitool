// SPDX-License-Identifier: 0BSD
using System.Globalization;
using System.Runtime.ExceptionServices;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models.Catalog;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Inspection;
using Slfx77.Multitool.Core.Models.Inspection.Dump;
using Slfx77.Multitool.Core.Models.Sources;
using Slfx77.Multitool.Media.Blender;
using Slfx77.Multitool.Media.Blender.Operations;
using Slfx77.Multitool.Media.Models;
using Slfx77.Multitool.Media.Processing.Models;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Composes AWE source adapters with Shared inspection, conversion, memory admission and output planning.</summary>
/// <remarks>GUI callers supply requests under existing source leases. File convenience methods own only a loose-folder
/// source for their invocation. Neither route passes through AWE's legacy export model or invokes a CLI command.</remarks>
public static class ModelWorkflow
{
    /// <summary>Registers original ASE, selected OMT shape and Granny model inputs with explicit reader fidelity and inspection limits.</summary>
    public static ModelSourceRegistry CreateReaders() => new([new AseModelSourceReader(), new OmtModelSourceReader(),
        new GrnModelSourceReader(), new Gr2ModelSourceReader()]);

    /// <summary>Registers the actual Shared GLB and Blender implementations, with portable external-tool discovery.</summary>
    public static ModelWriterRegistry CreateWriters() => new([new ModelGlbWriter(), new ModelBlendWriter()]);

    /// <summary>Captures declared source and writer capabilities from the existing registered implementations.</summary>
    /// <param name="cancellationToken">Cancels capability metadata enumeration.</param>
    /// <returns>The shared model format catalog without opening a selected model.</returns>
    public static ModelFormatCatalog CreateFormatCatalog(CancellationToken cancellationToken = default) =>
        ModelFormatCatalog.Capture(CreateReaders(), CreateWriters(), cancellationToken);

    /// <summary>Maps a loose model beneath an already-retained source root without acquiring another source owner.</summary>
    /// <param name="source">The caller's folder source, retained through processing and returned cleanup handles.</param>
    /// <param name="physicalRoot">The original folder opened by that source, not an inferred installed-game subdirectory.</param>
    /// <param name="path">The selected physical model file beneath the root.</param>
    /// <returns>Exact source-relative identity and separately retained physical output-collision identity.</returns>
    /// <exception cref="ArgumentException">The file traverses outside the declared source root.</exception>
    public static ModelInputItem CreateFileInput(IAssetSource source, string physicalRoot, string path) =>
        ModelFileSource.CreateInput(source, physicalRoot, path);

    /// <summary>Captures the common GUI/CLI conversion request under the caller's existing input ownership.</summary>
    /// <param name="inputs">The exact input occurrences retained by the caller.</param>
    /// <param name="output">The captured destination file or directory.</param>
    /// <param name="options">The shared writer and output options.</param>
    /// <param name="sourceMetersPerUnit">The explicit application source-unit assumption.</param>
    /// <param name="cancellationToken">Cancels metadata capture; the executable receives its independent job token.</param>
    /// <returns>The same cache, memory and source-unit policy for native controls and CLI.</returns>
    public static ModelConvertRequest CreateConversionRequest(IEnumerable<ModelInputItem> inputs, string output,
        ModelConvertOptions options, double? sourceMetersPerUnit, CancellationToken cancellationToken = default) =>
        CreateConversionRequest(inputs, output, options, sourceMetersPerUnit, null, cancellationToken);

    /// <summary>Captures an optional original OMT shape ordinal alongside the existing source units and writer options.</summary>
    /// <param name="inputs">The caller's retained exact source occurrences.</param>
    /// <param name="output">The captured destination.</param>
    /// <param name="options">Shared writer, scale and replacement options.</param>
    /// <param name="sourceMetersPerUnit">An explicit physical unit assumption.</param>
    /// <param name="omtShapeOrdinal">An original directory entry ordinal, or null to select the sole shape.</param>
    /// <param name="cancellationToken">Cancels request capture; execution receives its independent job token.</param>
    public static ModelConvertRequest CreateConversionRequest(IEnumerable<ModelInputItem> inputs, string output,
        ModelConvertOptions options, double? sourceMetersPerUnit, int? omtShapeOrdinal, CancellationToken cancellationToken = default) =>
        CreateConversionRequest(inputs, output, options, sourceMetersPerUnit, omtShapeOrdinal, null, cancellationToken);

    /// <summary>Captures explicit Granny animation selection with existing source-unit, shape and writer options.</summary>
    /// <param name="inputs">Exact retained source occurrences; callers retain ownership until conversion retires.</param>
    /// <param name="output">The captured destination.</param>
    /// <param name="options">Shared writer, scale and replacement options.</param>
    /// <param name="sourceMetersPerUnit">An explicit physical unit assumption.</param>
    /// <param name="omtShapeOrdinal">The original OMT shape ordinal; invalid for Granny inputs.</param>
    /// <param name="readerOptions">Only declared Granny selection keys; units and shape cannot be overridden.</param>
    /// <param name="cancellationToken">Cancels request capture; execution receives its independent job token.</param>
    public static ModelConvertRequest CreateConversionRequest(IEnumerable<ModelInputItem> inputs, string output,
        ModelConvertOptions options, double? sourceMetersPerUnit, int? omtShapeOrdinal,
        IReadOnlyDictionary<string, string>? readerOptions, CancellationToken cancellationToken = default)
        => CreateConversionRequest(inputs, output, options, sourceMetersPerUnit, omtShapeOrdinal, readerOptions,
            null, null, cancellationToken);

    /// <summary>Captures conversion with independent file and borrowed-stream reports using Shared's existing schema.</summary>
    /// <param name="inputs">Exact retained input occurrences, whose sources remain owned by the caller.</param>
    /// <param name="output">The captured model destination.</param>
    /// <param name="options">Shared writer, scale, layers and model replacement policy.</param>
    /// <param name="sourceMetersPerUnit">An explicit physical source-unit assumption.</param>
    /// <param name="omtShapeOrdinal">Optional original OMT shape ordinal.</param>
    /// <param name="readerOptions">Explicit immutable reader choices captured before execution.</param>
    /// <param name="reportPath">Optional JSON report filename; existing reports are never overwritten.</param>
    /// <param name="reportStream">Optional caller-owned JSON destination, retained exclusively through execution and never closed here.</param>
    /// <param name="cancellationToken">Cancels request capture; the operation has its independent execution token.</param>
    /// <returns>The existing executable request with report destinations retained separately from model output.</returns>
    public static ModelConvertRequest CreateConversionRequest(IEnumerable<ModelInputItem> inputs, string output,
        ModelConvertOptions options, double? sourceMetersPerUnit, int? omtShapeOrdinal,
        IReadOnlyDictionary<string, string>? readerOptions, string? reportPath, Stream? reportStream,
        CancellationToken cancellationToken = default)
    {
        var appOptions = Options(sourceMetersPerUnit, omtShapeOrdinal, readerOptions);
        return new(new ModelOutputRequest(inputs, output, options, reportPath, cancellationToken),
            _ => new AseModelReadCache(), item => EstimateMemory(item, appOptions), appOptions: appOptions,
            reportStream: reportStream)
        { MemoryPreflight = Gr2ConversionMemoryPreflight.Instance };
    }

    /// <summary>Captures inspection choices under the same retained source and companion policy as conversion.</summary>
    /// <param name="input">The exact source occurrence; the caller retains its source through inspection and cleanup.</param>
    /// <param name="sourceMetersPerUnit">Optional physical source-unit assumption; omission remains unknown.</param>
    /// <param name="omtShapeOrdinal">Optional original OMT shape ordinal.</param>
    /// <param name="readerOptions">Explicit Granny animation choices copied before the operation begins.</param>
    /// <param name="cancellationToken">Cancels capture before creating any cache or opening input.</param>
    /// <returns>An immutable request with all registered writer plans and the selected companion memory allowance.</returns>
    /// <exception cref="ArgumentException">A reader key attempts to override separately owned units/shape or is unsupported.</exception>
    public static ModelInfoRequest CreateInspectionRequest(ModelInputItem input, double? sourceMetersPerUnit,
        int? omtShapeOrdinal = null, IReadOnlyDictionary<string, string>? readerOptions = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        cancellationToken.ThrowIfCancellationRequested();
        var appOptions = Options(sourceMetersPerUnit, omtShapeOrdinal, readerOptions);
        return new(input, _ => new AseModelReadCache(), item => EstimateMemory(item, appOptions),
            appOptions: appOptions);
    }

    /// <summary>Captures pixel-free document serialization while borrowing the caller's output and retained source.</summary>
    /// <param name="input">The exact source occurrence, retained through execution and returned cleanup handles.</param>
    /// <param name="output">The borrowed UTF-8 destination, never closed by the operation.</param>
    /// <param name="includeNative">Whether to retain full source-native payloads instead of metadata only.</param>
    /// <param name="sourceMetersPerUnit">Optional physical source units; omission remains unknown.</param>
    /// <param name="omtShapeOrdinal">Optional original OMT shape ordinal.</param>
    /// <param name="readerOptions">Explicit Granny animation choices copied before execution.</param>
    /// <param name="cancellationToken">Cancels capture before opening input or writing output.</param>
    /// <returns>The Shared dump request using the same cache and companion allowance as inspection.</returns>
    public static ModelDumpRequest CreateDumpRequest(ModelInputItem input, Stream output, bool includeNative = false,
        double? sourceMetersPerUnit = null, int? omtShapeOrdinal = null,
        IReadOnlyDictionary<string, string>? readerOptions = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        cancellationToken.ThrowIfCancellationRequested();
        var appOptions = Options(sourceMetersPerUnit, omtShapeOrdinal, readerOptions);
        return new(input, output, _ => new AseModelReadCache(), item => EstimateMemory(item, appOptions),
            includeNative, appOptions: appOptions);
    }

    /// <summary>Captures pixel-free reading and normalized-document structural validation without requesting writer work.</summary>
    /// <param name="input">The exact source occurrence, borrowed through validation and returned cleanup handles.</param>
    /// <param name="sourceMetersPerUnit">Optional physical source-unit assumption; omission remains unknown.</param>
    /// <param name="omtShapeOrdinal">Optional original OMT shape ordinal.</param>
    /// <param name="readerOptions">Explicit source-relative Granny animation choices copied before execution.</param>
    /// <param name="cancellationToken">Cancels capture before opening input or creating a cache.</param>
    /// <returns>An inspection-purpose request with no writer plans or fidelity resolution.</returns>
    /// <remarks>The Shared read lifetime validates the normalized document. Success does not establish that every original
    /// source declaration is supported, that encoded pixels decode, or that any writer can preserve the model.</remarks>
    public static ModelInfoRequest CreateValidationRequest(ModelInputItem input, double? sourceMetersPerUnit = null,
        int? omtShapeOrdinal = null, IReadOnlyDictionary<string, string>? readerOptions = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        cancellationToken.ThrowIfCancellationRequested();
        var appOptions = Options(sourceMetersPerUnit, omtShapeOrdinal, readerOptions);
        return new(input, _ => new AseModelReadCache(), item => EstimateMemory(item, appOptions),
            writers: Array.Empty<ModelConvertOptions>(), appOptions: appOptions);
    }

    /// <summary>Captures one writer's actual admission using the same preparation, source and memory policy as conversion.</summary>
    /// <param name="input">The exact source occurrence, borrowed until resolution and returned cleanup handles retire.</param>
    /// <param name="options">The selected registered writer and its immutable scale, layer and writer options.</param>
    /// <param name="sourceMetersPerUnit">The explicit physical source-unit assumption required by conversion readers.</param>
    /// <param name="omtShapeOrdinal">Optional original OMT shape ordinal.</param>
    /// <param name="readerOptions">Explicit Granny animation choices copied before the operation begins.</param>
    /// <param name="cancellationToken">Cancels capture before opening input or creating a cache.</param>
    /// <returns>An inspection request resolving every admission row for one writer without creating model output.</returns>
    /// <exception cref="ArgumentException">A reader option attempts to override separately owned settings or is unsupported.</exception>
    public static ModelInfoRequest CreateFidelityRequest(ModelInputItem input, ModelConvertOptions options,
        double? sourceMetersPerUnit, int? omtShapeOrdinal = null,
        IReadOnlyDictionary<string, string>? readerOptions = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        var appOptions = Options(sourceMetersPerUnit, omtShapeOrdinal, readerOptions);
        return new(input, _ => new AseModelReadCache(), item => EstimateMemory(item, appOptions),
            writers: [options], appOptions: appOptions, resolveFidelity: true);
    }

    /// <summary>Inspects an existing retained source without taking source or companion ownership.</summary>
    public static Task<ModelInfoResult> InfoAsync(ModelInfoRequest request, CancellationToken cancellationToken = default) =>
        InfoAsync(request, ModelProcessMemoryObserver.CreateGate(), cancellationToken);

    /// <summary>Retains the real inspection operation with an explicitly supplied capacity observer.</summary>
    /// <param name="request">The retained source and captured reader choices.</param>
    /// <param name="memoryGate">The admission gate; its fixed thresholds remain unchanged.</param>
    /// <param name="cancellationToken">Cancels admission, inspection and cleanup.</param>
    /// <returns>The ordinary Shared inspection result.</returns>
    internal static Task<ModelInfoResult> InfoAsync(ModelInfoRequest request, ModelMemoryGate memoryGate,
        CancellationToken cancellationToken) =>
        new ModelInfoOperation(CreateReaders(), CreateWriters(), memoryGate)
            .ExecuteAsync(request, cancellationToken);

    /// <summary>Inspects one named loose file while retaining its containing folder and encoded companions.</summary>
    /// <param name="input">An existing file; directory and archive expansion are separate adapter work.</param>
    /// <param name="sourceMetersPerUnit">Optional explicit physical-scale assumption; absent inspection units remain unknown.</param>
    /// <param name="cancellationToken">Cancels probing, admission, reading and writer planning.</param>
    /// <returns>The Shared metadata and per-writer plan result, with original failures retained.</returns>
    public static Task<ModelInfoResult> InfoAsync(string input, double? sourceMetersPerUnit,
        CancellationToken cancellationToken = default) => InfoAsync(input, sourceMetersPerUnit, null, cancellationToken);

    /// <summary>Inspects an exact selected OMT shape or a sole model while preserving the original loose-file ownership policy.</summary>
    public static Task<ModelInfoResult> InfoAsync(string input, double? sourceMetersPerUnit, int? omtShapeOrdinal,
        CancellationToken cancellationToken = default) =>
        InfoAsync(input, sourceMetersPerUnit, omtShapeOrdinal, null, cancellationToken);

    /// <summary>Inspects one named model under an explicitly retained companion root without expanding a batch.</summary>
    /// <param name="input">The existing loose model path, independent of the optional source root.</param>
    /// <param name="sourceMetersPerUnit">Optional physical source-unit assumption.</param>
    /// <param name="omtShapeOrdinal">Optional exact OMT directory ordinal.</param>
    /// <param name="sourceRoot">Optional containing companion root; null retains the existing input-folder default.</param>
    /// <param name="cancellationToken">Cancels mapping, probing, reading and planning.</param>
    /// <returns>The same Shared inspection result and format-specific capability decisions.</returns>
    public static Task<ModelInfoResult> InfoAsync(string input, double? sourceMetersPerUnit, int? omtShapeOrdinal,
        string? sourceRoot, CancellationToken cancellationToken)
        => InfoAsync(input, sourceMetersPerUnit, omtShapeOrdinal, null, sourceRoot, cancellationToken);

    /// <summary>Inspects a model with explicit animation choices scoped to its retained companion root.</summary>
    /// <param name="input">The original loose model beneath the source root.</param>
    /// <param name="sourceMetersPerUnit">Optional physical source-unit assumption.</param>
    /// <param name="omtShapeOrdinal">Optional original OMT shape ordinal.</param>
    /// <param name="readerOptions">Explicit own/external Granny animation choices; omission preserves the rest pose.</param>
    /// <param name="sourceRoot">Optional companion folder; null preserves the input-folder default.</param>
    /// <param name="cancellationToken">Cancels mapping, admission, inspection and writer planning.</param>
    /// <returns>The unchanged Shared inspection result with original input, companion and writer failures retained.</returns>
    public static async Task<ModelInfoResult> InfoAsync(string input, double? sourceMetersPerUnit, int? omtShapeOrdinal,
        IReadOnlyDictionary<string, string>? readerOptions, string? sourceRoot, CancellationToken cancellationToken)
    {
        await using var source = await ModelFileSource.OpenAsync(input, sourceRoot, cancellationToken).ConfigureAwait(false);
        var request = CreateInspectionRequest(source.Input, sourceMetersPerUnit, omtShapeOrdinal, readerOptions, cancellationToken);
        var result = await InfoAsync(request, cancellationToken).ConfigureAwait(false);
        await RetireReturnedResourcesAsync(result).ConfigureAwait(false);
        return result;
    }

    /// <summary>Streams a retained normalized document through Shared without taking source or output ownership.</summary>
    /// <param name="request">Captured source selection and borrowed UTF-8 destination.</param>
    /// <param name="cancellationToken">Cancels inspection and serialization.</param>
    /// <returns>The Shared terminal result, including any resources requiring another cleanup attempt.</returns>
    public static Task<ModelDumpResult> DumpAsync(ModelDumpRequest request, CancellationToken cancellationToken = default) =>
        new ModelDumpOperation(CreateReaders(), ModelProcessMemoryObserver.CreateGate()).ExecuteAsync(request, cancellationToken);

    /// <summary>Dumps one original model while retaining its companion folder through serialization and cleanup.</summary>
    /// <param name="input">The loose model beneath the selected companion root.</param>
    /// <param name="output">The borrowed UTF-8 destination; no writer or output-file planner runs.</param>
    /// <param name="includeNative">Whether to retain full source-native payloads instead of metadata only.</param>
    /// <param name="sourceMetersPerUnit">Optional physical units; omission remains unknown.</param>
    /// <param name="omtShapeOrdinal">Optional original OMT shape ordinal.</param>
    /// <param name="readerOptions">Explicit Granny animation choices within the retained root.</param>
    /// <param name="sourceRoot">Optional companion folder, or null for the input-folder default.</param>
    /// <param name="cancellationToken">Cancels source mapping, inspection and serialization.</param>
    /// <returns>The unchanged terminal dump result after returned input/cache retirement is retried.</returns>
    public static async Task<ModelDumpResult> DumpAsync(string input, Stream output, bool includeNative = false,
        double? sourceMetersPerUnit = null, int? omtShapeOrdinal = null,
        IReadOnlyDictionary<string, string>? readerOptions = null, string? sourceRoot = null,
        CancellationToken cancellationToken = default)
    {
        await using var source = await ModelFileSource.OpenAsync(input, sourceRoot, cancellationToken).ConfigureAwait(false);
        var request = CreateDumpRequest(source.Input, output, includeNative, sourceMetersPerUnit, omtShapeOrdinal,
            readerOptions, cancellationToken);
        var result = await DumpAsync(request, cancellationToken).ConfigureAwait(false);
        await RetireReturnedResourcesAsync(result).ConfigureAwait(false);
        return result;
    }

    /// <summary>Validates one loose model's normalized structure under its retained source and companion lifetime.</summary>
    /// <param name="input">The original loose model beneath the selected source root.</param>
    /// <param name="sourceMetersPerUnit">Optional physical source-unit assumption; omission remains unknown.</param>
    /// <param name="omtShapeOrdinal">Optional original OMT shape ordinal.</param>
    /// <param name="readerOptions">Explicit Granny animation choices within the retained source.</param>
    /// <param name="sourceRoot">Optional companion folder; null preserves the input-folder default.</param>
    /// <param name="cancellationToken">Cancels mapping, admission, reading and structural validation.</param>
    /// <returns>The existing Shared inspection result without writer reports, pixel decoding or model output.</returns>
    /// <remarks>Validation covers the normalized document produced by the selected reader, not complete support for all source bytes.</remarks>
    public static async Task<ModelInfoResult> ValidateAsync(string input, double? sourceMetersPerUnit = null,
        int? omtShapeOrdinal = null, IReadOnlyDictionary<string, string>? readerOptions = null,
        string? sourceRoot = null, CancellationToken cancellationToken = default)
    {
        await using var source = await ModelFileSource.OpenAsync(input, sourceRoot, cancellationToken).ConfigureAwait(false);
        var request = CreateValidationRequest(source.Input, sourceMetersPerUnit, omtShapeOrdinal, readerOptions,
            cancellationToken);
        var result = await InfoAsync(request, cancellationToken).ConfigureAwait(false);
        await RetireReturnedResourcesAsync(result).ConfigureAwait(false);
        return result;
    }

    /// <summary>Resolves one writer's admission for a loose source while retaining its original companion folder.</summary>
    /// <param name="input">The original loose model beneath the selected source root.</param>
    /// <param name="format">The selected registered writer identifier.</param>
    /// <param name="scale">A positive output multiplier after source units are converted to meters.</param>
    /// <param name="sourceMetersPerUnit">The explicit physical source-unit assumption.</param>
    /// <param name="omtShapeOrdinal">Optional original OMT shape ordinal.</param>
    /// <param name="readerOptions">Explicit Granny animation choices within the retained source.</param>
    /// <param name="sourceRoot">Optional companion folder; null preserves the input-folder default.</param>
    /// <param name="cancellationToken">Cancels mapping, admission, source preparation and fidelity resolution.</param>
    /// <returns>The existing Shared metadata and complete admission rows, without invoking writer output or creating a model file.</returns>
    public static async Task<ModelInfoResult> FidelityAsync(string input, string format, double scale,
        double? sourceMetersPerUnit, int? omtShapeOrdinal = null,
        IReadOnlyDictionary<string, string>? readerOptions = null, string? sourceRoot = null,
        CancellationToken cancellationToken = default)
    {
        await using var source = await ModelFileSource.OpenAsync(input, sourceRoot, cancellationToken).ConfigureAwait(false);
        var request = CreateFidelityRequest(source.Input, new ModelConvertOptions(format, scale), sourceMetersPerUnit,
            omtShapeOrdinal, readerOptions, cancellationToken);
        var result = await InfoAsync(request, cancellationToken).ConfigureAwait(false);
        await RetireReturnedResourcesAsync(result).ConfigureAwait(false);
        return result;
    }

    /// <summary>Captures package preparation with the same readers, source units, companion allowance and cache as conversion.</summary>
    /// <param name="input">The exact occurrence whose source remains owned by the caller through cleanup.</param>
    /// <param name="output">An exact ZIP destination, interpreted independently of the source root.</param>
    /// <param name="options">Shared Blender preparation, output scale and replacement options.</param>
    /// <param name="sourceMetersPerUnit">The required physical source-unit assumption.</param>
    /// <param name="omtShapeOrdinal">Optional original OMT shape ordinal.</param>
    /// <param name="readerOptions">Explicit Granny choices captured before source reading.</param>
    /// <param name="cancellationToken">Cancels capture before any input is opened.</param>
    /// <returns>The Shared package request; it neither discovers nor launches Blender.</returns>
    /// <exception cref="ArgumentException">Units are absent or a reader choice overrides independently owned settings.</exception>
    public static ModelPackageRequest CreatePackageRequest(ModelInputItem input, string output,
        ModelConvertOptions options, double? sourceMetersPerUnit, int? omtShapeOrdinal = null,
        IReadOnlyDictionary<string, string>? readerOptions = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        if (sourceMetersPerUnit is null)
            throw new ArgumentException("Package preparation requires explicit source meters per unit.", nameof(sourceMetersPerUnit));
        var appOptions = Options(sourceMetersPerUnit, omtShapeOrdinal, readerOptions);
        return new(input, Path.GetFullPath(output), _ => new AseModelReadCache(), item => EstimateMemory(item, appOptions),
            options, appOptions: appOptions);
    }

    /// <summary>Prepares a package from a retained source using Shared's admission, staging and cleanup implementation.</summary>
    /// <param name="request">Captured input, reader selection and destination; its source remains owned by the caller.</param>
    /// <param name="cancellationToken">Cancels preparation and output publication.</param>
    /// <returns>The Shared result, including any resources requiring another cleanup attempt before source release.</returns>
    public static Task<ModelPackageResult> PackageAsync(ModelPackageRequest request, CancellationToken cancellationToken = default) =>
        PackageAsync(request, ModelProcessMemoryObserver.CreateGate(), cancellationToken);

    /// <summary>Retains package preparation and ownership with an explicitly supplied capacity observer.</summary>
    /// <param name="request">The retained input, reader choices and package destination.</param>
    /// <param name="memoryGate">The admission gate; its fixed thresholds remain unchanged.</param>
    /// <param name="cancellationToken">Cancels preparation and publication.</param>
    /// <returns>The ordinary Shared package result.</returns>
    internal static Task<ModelPackageResult> PackageAsync(ModelPackageRequest request, ModelMemoryGate memoryGate,
        CancellationToken cancellationToken) =>
        new ModelPackageOperation(CreateReaders(), memoryGate).ExecuteAsync(request, cancellationToken);

    /// <summary>Prepares one original model and its companions as a ZIP while retaining the source through cleanup.</summary>
    /// <param name="input">The loose model beneath the selected companion root.</param>
    /// <param name="output">The exact ZIP filename; no Blender executable is required.</param>
    /// <param name="scale">A positive multiplier after source-unit conversion to meters.</param>
    /// <param name="overwrite">Whether an existing package may be replaced.</param>
    /// <param name="sourceMetersPerUnit">The explicit physical source-unit assumption.</param>
    /// <param name="omtShapeOrdinal">Optional original OMT shape ordinal.</param>
    /// <param name="readerOptions">Explicit Granny animation choices scoped to the retained source root.</param>
    /// <param name="sourceRoot">Optional companion folder, or null for the model's containing folder.</param>
    /// <param name="cancellationToken">Cancels mapping, preparation and publication.</param>
    /// <returns>The Shared outcome with original failures retained after returned cleanup handles are retried.</returns>
    public static async Task<ModelPackageResult> PackageAsync(string input, string output, double scale, bool overwrite,
        double? sourceMetersPerUnit, int? omtShapeOrdinal = null, IReadOnlyDictionary<string, string>? readerOptions = null,
        string? sourceRoot = null, CancellationToken cancellationToken = default)
    {
        await using var source = await ModelFileSource.OpenAsync(input, sourceRoot, cancellationToken).ConfigureAwait(false);
        var request = CreatePackageRequest(source.Input, output, new ModelConvertOptions("blend", scale, overwrite),
            sourceMetersPerUnit, omtShapeOrdinal, readerOptions, cancellationToken);
        var result = await PackageAsync(request, cancellationToken).ConfigureAwait(false);
        await RetireReturnedResourcesAsync(result).ConfigureAwait(false);
        return result;
    }

    /// <summary>Converts existing retained inputs through one shared registry and serial executable operation.</summary>
    public static Task<ModelConvertResult> ConvertAsync(ModelConvertRequest request, CancellationToken cancellationToken = default) =>
        ConvertAsync(request, ModelProcessMemoryObserver.CreateGate(), cancellationToken);

    /// <summary>Retains registered readers, writers and planning with an explicitly supplied capacity observer.</summary>
    /// <param name="request">The retained sources and captured conversion choices.</param>
    /// <param name="memoryGate">The admission gate; its fixed thresholds remain unchanged.</param>
    /// <param name="cancellationToken">Cancels conversion and publication.</param>
    /// <returns>The ordinary Shared conversion result.</returns>
    internal static Task<ModelConvertResult> ConvertAsync(ModelConvertRequest request, ModelMemoryGate memoryGate,
        CancellationToken cancellationToken)
    {
        var writers = CreateWriters();
        return new ModelConvertOperation(new ModelOutputPlanner(CreateReaders(), writers), writers,
            memoryGate).ExecuteAsync(request, cancellationToken);
    }

    /// <summary>Converts one loose file with Shared skip, overwrite, exact destination and failure semantics.</summary>
    /// <param name="input">The named source file.</param>
    /// <param name="output">A destination file or directory interpreted by Shared.</param>
    /// <param name="format">The registered writer ID: glb or blend.</param>
    /// <param name="scale">A positive output multiplier after source meters-per-unit conversion.</param>
    /// <param name="overwrite">Whether the named output may replace an existing file.</param>
    /// <param name="sourceMetersPerUnit">The required explicit source-scale assumption for current AWE conversion.</param>
    /// <param name="cancellationToken">Cancels planning, reading, writing and bounded external execution.</param>
    /// <returns>Shared per-item results; successful outputs survive other item failures.</returns>
    public static Task<ModelConvertResult> ConvertAsync(string input, string output, string format, double scale,
        bool overwrite, double? sourceMetersPerUnit, CancellationToken cancellationToken = default) =>
        ConvertAsync(input, output, format, scale, overwrite, sourceMetersPerUnit, null, cancellationToken);

    /// <summary>Converts an exact selected OMT shape using the same executable job and output policy as ASE.</summary>
    public static async Task<ModelConvertResult> ConvertAsync(string input, string output, string format, double scale,
        bool overwrite, double? sourceMetersPerUnit, int? omtShapeOrdinal, CancellationToken cancellationToken = default)
        => await ConvertAsync(input, output, format, scale, overwrite, sourceMetersPerUnit, omtShapeOrdinal,
            null, cancellationToken).ConfigureAwait(false);

    /// <summary>Converts one loose original model with explicit retained-source Granny animation selection.</summary>
    /// <param name="input">Existing loose model file.</param><param name="output">Destination file or directory.</param>
    /// <param name="format">Shared writer identifier.</param><param name="scale">Positive output multiplier.</param>
    /// <param name="overwrite">Whether existing output may be replaced.</param>
    /// <param name="sourceMetersPerUnit">The explicit source scale assumption.</param>
    /// <param name="omtShapeOrdinal">Optional OMT shape selection, invalid for Granny inputs.</param>
    /// <param name="readerOptions">Declared Granny options relative to the model's retained containing folder.</param>
    /// <param name="cancellationToken">Cancels planning, source preparation, writing and cleanup boundaries.</param>
    public static Task<ModelConvertResult> ConvertAsync(string input, string output, string format, double scale,
        bool overwrite, double? sourceMetersPerUnit, int? omtShapeOrdinal,
        IReadOnlyDictionary<string, string>? readerOptions, CancellationToken cancellationToken = default) =>
        ConvertAsync(input, output, format, scale, overwrite, sourceMetersPerUnit, omtShapeOrdinal,
            readerOptions, null, cancellationToken);

    /// <summary>Converts one named model while retaining an explicit folder root for all selected companions.</summary>
    /// <param name="input">The original loose model; it must lie inside the declared source root.</param>
    /// <param name="output">The unchanged named-file destination or output directory.</param>
    /// <param name="format">The registered Shared writer identifier.</param>
    /// <param name="scale">A positive output multiplier after source units are converted to meters.</param>
    /// <param name="overwrite">Whether the output may replace an existing model.</param>
    /// <param name="sourceMetersPerUnit">An explicit source-unit assumption.</param>
    /// <param name="omtShapeOrdinal">Optional original OMT shape ordinal.</param>
    /// <param name="readerOptions">Explicit reader choices relative to the retained source root.</param>
    /// <param name="sourceRoot">Optional companion root; null preserves the model's containing folder.</param>
    /// <param name="cancellationToken">Cancels mapping, planning, reading and conversion.</param>
    /// <returns>The existing per-item result, including successful outputs and individual failures.</returns>
    public static Task<ModelConvertResult> ConvertAsync(string input, string output, string format, double scale,
        bool overwrite, double? sourceMetersPerUnit, int? omtShapeOrdinal,
        IReadOnlyDictionary<string, string>? readerOptions, string? sourceRoot, CancellationToken cancellationToken)
        => ConvertAsync(input, output, format, scale, overwrite, sourceMetersPerUnit, omtShapeOrdinal,
            readerOptions, sourceRoot, null, null, cancellationToken);

    /// <summary>Converts a named model or recursive folder while Shared streams detailed results to independent destinations.</summary>
    /// <param name="input">The original loose model or folder beneath the retained source root.</param>
    /// <param name="output">The model destination file or directory.</param>
    /// <param name="format">The registered Shared writer identifier.</param>
    /// <param name="scale">The positive output multiplier after source-unit conversion.</param>
    /// <param name="overwrite">Whether model outputs may be replaced; reports never use this policy.</param>
    /// <param name="sourceMetersPerUnit">The explicit source-unit assumption.</param>
    /// <param name="omtShapeOrdinal">Optional original OMT shape ordinal for a named file; folder batches expand every shape.</param>
    /// <param name="readerOptions">Explicit Granny choices relative to the retained root, applied only to Granny entries in folders.</param>
    /// <param name="sourceRoot">Optional companion folder; null uses the input folder or named model's containing folder.</param>
    /// <param name="reportPath">Optional JSON filename interpreted from the current directory, independently of the source root.</param>
    /// <param name="reportStream">Borrowed exclusive report stream; the caller retains ownership after success or failure.</param>
    /// <param name="cancellationToken">Cancels conversion; Shared finalizes terminal report accounting independently.</param>
    /// <returns>Unchanged per-item outcomes with report failures separate from successful model outputs.</returns>
    public static Task<ModelConvertResult> ConvertAsync(string input, string output, string format, double scale,
        bool overwrite, double? sourceMetersPerUnit, int? omtShapeOrdinal,
        IReadOnlyDictionary<string, string>? readerOptions, string? sourceRoot, string? reportPath, Stream? reportStream,
        CancellationToken cancellationToken) =>
        ConvertAsync(input, output, format, scale, overwrite, sourceMetersPerUnit, omtShapeOrdinal,
            readerOptions, sourceRoot, reportPath, reportStream, ModelProcessMemoryObserver.CreateGate(), cancellationToken);

    /// <summary>Converts a named file or folder through the normal ownership and reporting route with explicit admission.</summary>
    /// <param name="input">The original loose model or folder.</param><param name="output">The model destination.</param>
    /// <param name="format">The registered writer identifier.</param><param name="scale">The positive output multiplier.</param>
    /// <param name="overwrite">Whether model outputs may be replaced.</param>
    /// <param name="sourceMetersPerUnit">The explicit physical source-unit assumption.</param>
    /// <param name="omtShapeOrdinal">Optional original OMT shape ordinal for a named file.</param>
    /// <param name="readerOptions">Captured reader choices.</param><param name="sourceRoot">Optional companion folder.</param>
    /// <param name="reportPath">Optional independent JSON filename.</param><param name="reportStream">Borrowed report destination.</param>
    /// <param name="memoryGate">The admission gate; its fixed thresholds remain unchanged.</param>
    /// <param name="cancellationToken">Cancels conversion and cleanup.</param>
    /// <returns>The normal per-item outcomes after source retirement.</returns>
    internal static async Task<ModelConvertResult> ConvertAsync(string input, string output, string format, double scale,
        bool overwrite, double? sourceMetersPerUnit, int? omtShapeOrdinal,
        IReadOnlyDictionary<string, string>? readerOptions, string? sourceRoot, string? reportPath, Stream? reportStream,
        ModelMemoryGate memoryGate,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(memoryGate);
        cancellationToken.ThrowIfCancellationRequested();
        if (Directory.Exists(input))
        {
            if (omtShapeOrdinal is not null)
                throw new ArgumentException("--omt-shape-ordinal selects one named container; folder conversion expands every original shape.", nameof(omtShapeOrdinal));
            var capturedOptions = Options(null, null, readerOptions);
            await using var directory = await ModelDirectorySource.OpenAsync(input, sourceRoot, capturedOptions,
                cancellationToken).ConfigureAwait(false);
            var batch = CreateConversionRequest(directory.Inputs, output,
                new ModelConvertOptions(format, scale, overwrite), sourceMetersPerUnit, null, null,
                reportPath, reportStream, cancellationToken);
            var batchResult = await ConvertAsync(batch, memoryGate, cancellationToken).ConfigureAwait(false);
            await RetireReturnedResourcesAsync(batchResult).ConfigureAwait(false);
            return batchResult;
        }
        await using var source = await ModelFileSource.OpenAsync(input, sourceRoot, cancellationToken).ConfigureAwait(false);
        var request = CreateConversionRequest([source.Input], output,
            new ModelConvertOptions(format, scale, overwrite), sourceMetersPerUnit, omtShapeOrdinal, readerOptions,
            reportPath, reportStream, cancellationToken);
        var result = await ConvertAsync(request, memoryGate, cancellationToken).ConfigureAwait(false);
        await RetireReturnedResourcesAsync(result).ConfigureAwait(false);
        return result;
    }

    /// <summary>Discovers original archive model occurrences and converts them with the same request and writers as Files.</summary>
    /// <param name="input">An explicitly selected OMT container, InstallShield cabinet or supported disc image.</param>
    /// <param name="output">The output directory or exact filename accepted by the existing planner.</param>
    /// <param name="format">The registered GLB or Blender writer identifier.</param>
    /// <param name="scale">A positive multiplier applied after source-unit conversion.</param>
    /// <param name="overwrite">Whether existing model outputs may be replaced; report files remain independent.</param>
    /// <param name="sourceMetersPerUnit">The explicit source-unit assumption.</param>
    /// <param name="readerOptions">Frozen Granny choices, applied only to content-recognized Granny inputs.</param>
    /// <param name="reportPath">An optional independent JSON report filename.</param>
    /// <param name="reportStream">An optional borrowed report stream, left open.</param>
    /// <param name="cancellationToken">Cancels discovery, source reads, planning and conversion.</param>
    /// <returns>Shared per-item results, preserving successful sibling outputs and exact source provenance.</returns>
    /// <exception cref="ModelSourceRetirementException">Cleanup failed; the exception retains the ordered source owner for retry.</exception>
    public static Task<ModelConvertResult> ConvertArchiveAsync(string input, string output, string format,
        double scale, bool overwrite, double? sourceMetersPerUnit,
        IReadOnlyDictionary<string, string>? readerOptions, string? reportPath, Stream? reportStream,
        CancellationToken cancellationToken = default) =>
        ConvertArchiveAsync(input, output, format, scale, overwrite, sourceMetersPerUnit, readerOptions,
            reportPath, reportStream, ModelProcessMemoryObserver.CreateGate(), cancellationToken);

    /// <summary>Retains archive discovery, conversion and source retirement with explicitly supplied admission.</summary>
    /// <param name="input">The selected archive.</param><param name="output">The model destination.</param>
    /// <param name="format">The registered writer identifier.</param><param name="scale">The positive output multiplier.</param>
    /// <param name="overwrite">Whether model outputs may be replaced.</param>
    /// <param name="sourceMetersPerUnit">The explicit physical source-unit assumption.</param>
    /// <param name="readerOptions">Captured reader choices.</param><param name="reportPath">Optional independent JSON filename.</param>
    /// <param name="reportStream">Borrowed report destination.</param>
    /// <param name="memoryGate">The admission gate; its fixed thresholds remain unchanged.</param>
    /// <param name="cancellationToken">Cancels discovery, conversion and cleanup.</param>
    /// <returns>The normal per-item outcomes after source retirement.</returns>
    internal static async Task<ModelConvertResult> ConvertArchiveAsync(string input, string output, string format,
        double scale, bool overwrite, double? sourceMetersPerUnit,
        IReadOnlyDictionary<string, string>? readerOptions, string? reportPath, Stream? reportStream,
        ModelMemoryGate memoryGate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(memoryGate);
        cancellationToken.ThrowIfCancellationRequested();
        var capturedOptions = Options(null, null, readerOptions);
        var source = ArchiveAssetSources.Open(input, cancellationToken);
        ModelExportInputOwner? owner = null;
        ModelConvertResult? result = null;
        Exception? executionFailure = null;
        try
        {
            var models = await ModelArchiveSource.OpenAsync(AssetBrowserCatalog.FromArchive(source), null,
                capturedOptions, cancellationToken).ConfigureAwait(false);
            owner = new ModelExportInputOwner(models, source);
            var request = CreateConversionRequest(models.Inputs, output,
                new ModelConvertOptions(format, scale, overwrite), sourceMetersPerUnit, null, null,
                reportPath, reportStream, cancellationToken);
            result = await ConvertAsync(request, memoryGate, cancellationToken).ConfigureAwait(false);
            owner.Capture(result);
        }
        catch (Exception failure)
        {
            executionFailure = failure;
        }
        IAsyncDisposable retainedOwner = owner is null ? source : owner;
        try { await retainedOwner.DisposeAsync().ConfigureAwait(false); }
        catch (Exception cleanupFailure)
        {
            throw new ModelSourceRetirementException("Archive model inputs could not be retired.",
                retainedOwner, cleanupFailure, executionFailure);
        }
        if (executionFailure is not null) ExceptionDispatchInfo.Capture(executionFailure).Throw();
        return result!;
    }

    /// <summary>Retries failed inspection cleanup before a caller releases the exact input's retained source.</summary>
    /// <param name="result">The original inspection result; its cleanup diagnostic remains visible after a successful retry.</param>
    /// <returns>Completion after the returned input and cache have each received a retirement attempt.</returns>
    /// <remarks>Retirement is independent of selection cancellation and does not dispose the caller's source lease.</remarks>
    public static ValueTask RetireReturnedResourcesAsync(ModelInfoResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return RetireAsync(result.UnretiredInput, result.UnretiredCache);
    }

    /// <summary>Retries dump-input cleanup before a caller releases its retained source or borrowed output.</summary>
    /// <param name="result">The original dump result; its cleanup failure remains visible after a successful retry.</param>
    /// <returns>Completion after the returned input and cache have received another retirement attempt.</returns>
    public static ValueTask RetireReturnedResourcesAsync(ModelDumpResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return RetireAsync(result.UnretiredInput, result.UnretiredCache);
    }

    /// <summary>Retries failed package-input cleanup before a caller releases its retained source.</summary>
    /// <param name="result">The original result; its cleanup failure remains visible after a successful retry.</param>
    /// <returns>Completion after the returned input and cache have received another retirement attempt.</returns>
    public static ValueTask RetireReturnedResourcesAsync(ModelPackageResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return RetireAsync(result.UnretiredInput, result.UnretiredCache);
    }

    /// <summary>Drains explicit failed-cleanup handles before a GUI or convenience caller releases its source lease.</summary>
    /// <param name="result">The original operation result; any initial cleanup failure remains reportable.</param>
    /// <returns>Completion after every returned input and cache has received another retirement attempt.</returns>
    public static async ValueTask RetireReturnedResourcesAsync(ModelConvertResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        List<Exception>? failures = null;
        foreach (var item in result.Items)
        {
            try { await RetireAsync(item.UnretiredInput, item.UnretiredCache).ConfigureAwait(false); }
            catch (Exception failure) { (failures ??= []).Add(failure); }
        }
        if (failures is not null) throw new AggregateException("Model input retirement failed.", failures);
    }

    /// <summary>Validates and serializes the explicit reader option independently of writer output scaling.</summary>
    private static Dictionary<string, string> Options(double? factor, int? omtShapeOrdinal,
        IReadOnlyDictionary<string, string>? readerOptions = null)
    {
        var options = new Dictionary<string, string>();
        if (factor is { } value)
        {
            if (!double.IsFinite(value) || value <= 0)
                throw new ArgumentOutOfRangeException(nameof(factor), "Source meters per unit must be finite and positive.");
            options.Add(AseModelUnits.OptionName, value.ToString("R", CultureInfo.InvariantCulture));
        }
        if (omtShapeOrdinal is { } ordinal)
        {
            if (ordinal < 0) throw new ArgumentOutOfRangeException(nameof(omtShapeOrdinal), "The original OMT directory ordinal must be nonnegative.");
            options.Add(OmtModelSelection.OptionName, ordinal.ToString(CultureInfo.InvariantCulture));
        }
        if (readerOptions is not null)
            foreach (var (key, optionValue) in readerOptions)
            {
                if (!GrannyModelSourceOptions.IsOption(key))
                    throw new ArgumentException($"Unknown or separately owned model reader option '{key}'.", nameof(readerOptions));
                options.Add(key, optionValue);
            }
        return options;
    }

    /// <summary>Conservatively estimates every registered reader under the default rest-pose, no-external-animation selection.</summary>
    /// <remarks>Conversion requests add the separate companion allowance only when an external animation was captured.</remarks>
    public static ModelMemoryEstimate EstimateMemory(ModelInputItem item) => EstimateMemory(item, null);

    /// <summary>Accounts for content recognition and the exact captured per-request/per-input companion choices.</summary>
    /// <param name="item">The borrowed original input with immutable item options.</param>
    /// <param name="options">Captured operation choices, or null for the unchanged public default.</param>
    /// <returns>The existing estimate plus an independent explicit-outfit transient allowance when selected.</returns>
    /// <remarks>An outfit reserves its own 8x512 MiB encoded/expanded/geometry/native working allowance and
    /// 2x128 MiB companion allowance. Base external-animation admission remains independent and additive.
    /// These are conservative operation reservations, not a new decoder or an absolute process-memory limit.</remarks>
    private static ModelMemoryEstimate EstimateMemory(ModelInputItem item, Dictionary<string, string>? options)
    {
        var externalAnimation = options?.ContainsKey(GrannyModelSourceOptions.AnimationSourceOption) == true ||
            item.ReaderOptions.ContainsKey(GrannyModelSourceOptions.AnimationSourceOption);
        var outfit = options?.ContainsKey(GrannyModelSourceOptions.BfbbOutfitSourceOption) == true ||
            item.ReaderOptions.ContainsKey(GrannyModelSourceOptions.BfbbOutfitSourceOption);
        var outfitAllowance = outfit ? 8L * GrannyModelLoader.MaximumSourceBytes + 2L * AseModelReadCache.MaximumCompanionBytes : 0;
        return new ModelMemoryEstimate(item.Source.Entry.Length ?? GrannyModelLoader.MaximumSourceBytes,
            AseModelDocumentBuilder.MaximumGeometryBytes + 2L * AseModelReadCache.MaximumCompanionBytes + 512L * 1024 * 1024 +
                Math.Max(8L * AseModelDonorResolver.MaximumScannedBytes,
                    GrannyModelSourceRead.MaximumExpandedBytes + 512L * 1024 * 1024) +
                (externalAnimation ? Gr2ConversionMemoryPreflight.ConservativeAnimationBytes : 0) + outfitAllowance,
            "8x original source size (512 MiB if unknown), 512 MiB retained geometry, 2x 128 MiB encoded companions, " +
            "512 MiB writer/image workspace, plus the larger of ASE's 8x128 MiB donor scan or Granny's 512 MiB expanded sections and 512 MiB external decoded pixels. " +
            "The formats are mutually exclusive and content recognition, not the extension, selects the reader. " +
            (externalAnimation ? "Explicit external animation reserves another 8x512 MiB for its encoded, expanded and retained state. " : "No external animation was selected. ") +
            (outfit ? "The explicit outfit independently reserves another 8x512 MiB plus 2x128 MiB for its encoded/expanded model, owned geometry/native state and companion/image working storage. " : string.Empty) +
            "These are admission estimates, not hard process-memory limits; Shared physical reserves still apply.");
    }

    /// <summary>Retries returned synchronous-reader resources before retiring the convenience method's folder source.</summary>
    /// <remarks>No background decoder work exists in these source readers. Shared results retain any original cleanup failure.</remarks>
    private static async ValueTask RetireAsync(Stream? input, IModelReadCacheScope? cache)
    {
        try { if (input is not null) await input.DisposeAsync().ConfigureAwait(false); }
        finally { if (cache is not null) await cache.DisposeAsync().ConfigureAwait(false); }
    }
}
