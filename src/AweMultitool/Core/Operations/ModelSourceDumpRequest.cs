// SPDX-License-Identifier: 0BSD
using System.Collections.ObjectModel;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Inspection.Dump;

namespace AweMultitool.Core.Operations;

/// <summary>Captures source JSON export choices without opening the model or acquiring its source lease.</summary>
/// <remarks>The caller retains the input and all companions until execution and returned resource retirement finish.</remarks>
internal sealed class ModelSourceDumpRequest
{
    /// <summary>Snapshots bounded reader choices using the same validation as the portable source workflow.</summary>
    /// <param name="input">The exact retained source occurrence and physical input identity.</param>
    /// <param name="outputPath">The JSON filename, resolved at capture time.</param>
    /// <param name="includeNative">Whether to include full source-native payloads.</param>
    /// <param name="overwrite">Whether complete JSON may replace an existing independent destination.</param>
    /// <param name="sourceMetersPerUnit">Optional positive physical units; omission preserves unknown units.</param>
    /// <param name="omtShapeOrdinal">Optional original OMT directory ordinal.</param>
    /// <param name="readerOptions">Explicit Granny choices copied independently of later UI changes.</param>
    internal ModelSourceDumpRequest(ModelInputItem input, string outputPath, bool includeNative = false,
        bool overwrite = false, double? sourceMetersPerUnit = null, int? omtShapeOrdinal = null,
        IReadOnlyDictionary<string, string>? readerOptions = null)
    {
        var captured = ModelWorkflow.CreateDumpRequest(input, Stream.Null, includeNative,
            sourceMetersPerUnit, omtShapeOrdinal, readerOptions);
        Input = captured.Input;
        OutputPath = ModelPathPolicy.NormalizeAbsolute(outputPath);
        IncludeNative = includeNative;
        Overwrite = overwrite;
        SourceMetersPerUnit = sourceMetersPerUnit;
        OmtShapeOrdinal = omtShapeOrdinal;
        ReaderOptions = new ReadOnlyDictionary<string, string>(captured.AppOptions
            .Where(pair => GrannyModelSourceOptions.IsOption(pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal));
    }

    /// <summary>The exact borrowed source occurrence; this request never disposes its source.</summary>
    internal ModelInputItem Input { get; }
    /// <summary>The absolute destination captured before asynchronous work.</summary>
    internal string OutputPath { get; }
    /// <summary>Whether full native content is requested independently of preview state.</summary>
    internal bool IncludeNative { get; }
    /// <summary>Whether a completed dump may replace an independent output file.</summary>
    internal bool Overwrite { get; }
    /// <summary>The separately captured physical unit assumption, if supplied.</summary>
    internal double? SourceMetersPerUnit { get; }
    /// <summary>The original OMT directory ordinal, if selected.</summary>
    internal int? OmtShapeOrdinal { get; }
    /// <summary>The immutable Granny selection snapshot, excluding separately owned units and shape.</summary>
    internal IReadOnlyDictionary<string, string> ReaderOptions { get; }

    /// <summary>Binds the captured choices to a borrowed staging stream without transferring source ownership.</summary>
    /// <param name="output">The staging stream owned by Shared publication.</param>
    /// <param name="cancellationToken">Cancels before any source read or cache allocation.</param>
    /// <returns>The same request used by the portable source dump workflow.</returns>
    internal ModelDumpRequest CreateDumpRequest(Stream output, CancellationToken cancellationToken) =>
        ModelWorkflow.CreateDumpRequest(Input, output, IncludeNative, SourceMetersPerUnit,
            OmtShapeOrdinal, ReaderOptions, cancellationToken);
}
