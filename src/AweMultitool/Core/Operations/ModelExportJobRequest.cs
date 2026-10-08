using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Media.Blender.Operations;

namespace AweMultitool.Core.Operations;

/// <summary>Retains one model, package, source JSON or texture export for the same shared job presenter.</summary>
internal sealed class ModelExportJobRequest
{
    /// <summary>Captures original source JSON export under the caller's retained source lease.</summary>
    /// <param name="sourceDump">The immutable source choices and independent JSON destination.</param>
    /// <param name="reportFailure">Optional synchronous worker-thread failure observer; null preserves exception propagation.</param>
    /// <param name="inputOwner">Optional owner transferred to the shared presenter; retains returned readers before publication checks.</param>
    internal ModelExportJobRequest(ModelSourceDumpRequest sourceDump, Action<Exception>? reportFailure = null,
        ModelExportInputOwner? inputOwner = null)
    {
        ArgumentNullException.ThrowIfNull(sourceDump);
        SourceDump = sourceDump;
        ReportFailure = reportFailure;
        InputOwner = inputOwner;
    }

    /// <summary>Captures a direct source conversion under the caller's retained source lease.</summary>
    /// <param name="conversion">The same immutable request accepted by the Shared-backed CLI workflow.</param>
    /// <param name="completed">Worker-thread result observer; it must not update native controls.</param>
    /// <param name="inputOwner">Optional owner transferred to the shared presenter; receives returned handles before observers.</param>
    internal ModelExportJobRequest(ModelConvertRequest conversion, Action<ModelConvertResult> completed,
        ModelExportInputOwner? inputOwner = null)
    {
        ArgumentNullException.ThrowIfNull(conversion);
        ArgumentNullException.ThrowIfNull(completed);
        Conversion = conversion;
        ConversionCompleted = completed;
        InputOwner = inputOwner;
    }

    /// <summary>Captures an inspection package under the caller's retained source lease without launching Blender.</summary>
    /// <param name="package">The immutable request accepted by the Shared-backed CLI package workflow.</param>
    /// <param name="completed">Worker-thread result observer; it must not update native controls or release input ownership.</param>
    /// <param name="inputOwner">Optional owner transferred to the shared presenter; receives returned handles before observers.</param>
    internal ModelExportJobRequest(ModelPackageRequest package, Action<ModelPackageResult> completed,
        ModelExportInputOwner? inputOwner = null)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(completed);
        Package = package;
        PackageCompleted = completed;
        InputOwner = inputOwner;
    }

    /// <summary>Captures a model export without starting its preparation or writing.</summary>
    /// <param name="export">The prepared model or captured source recipe.</param>
    /// <param name="reportFailure">Optional synchronous worker-thread observer that records an individual failure and allows later items to run.</param>
    /// <param name="completed">Optional worker-thread observer retaining publication and fidelity results; it must not update native controls.</param>
    internal ModelExportJobRequest(ModelExportRequest export, Action<Exception>? reportFailure = null,
        Action<ModelExportResult>? completed = null)
    {
        ArgumentNullException.ThrowIfNull(export);
        Export = export;
        ReportFailure = reportFailure;
        ExportCompleted = completed;
    }

    /// <summary>Captures a prepared texture for the same pane-owned cancellation and output queue.</summary>
    /// <param name="texture">The retained PNG occurrence and its destination.</param>
    /// <param name="reportFailure">Optional synchronous failure observer; null preserves exception propagation.</param>
    internal ModelExportJobRequest(ModelTextureExportRequest texture, Action<Exception>? reportFailure = null)
    {
        ArgumentNullException.ThrowIfNull(texture);
        Texture = texture;
        ReportFailure = reportFailure;
    }

    /// <summary>The direct source conversion request, or null for a legacy prepared export.</summary>
    internal ModelConvertRequest? Conversion { get; }
    /// <summary>The result observer for direct conversion, retaining failures and skips beyond the presenter's count.</summary>
    internal Action<ModelConvertResult>? ConversionCompleted { get; }

    /// <summary>The transferred source-export owner; its presenter, not this item adapter, retires returned handles and sources.</summary>
    internal ModelExportInputOwner? InputOwner { get; }

    /// <summary>The Blender inspection package request, or null for another export kind.</summary>
    internal ModelPackageRequest? Package { get; }
    /// <summary>The package result observer, retaining skips and cleanup diagnostics independently of write counts.</summary>
    internal Action<ModelPackageResult>? PackageCompleted { get; }

    /// <summary>The original source JSON request, or null for another export kind.</summary>
    internal ModelSourceDumpRequest? SourceDump { get; }

    /// <summary>Gets the model input, or null for a texture item.</summary>
    internal ModelExportRequest? Export { get; }
    /// <summary>Gets the observer retaining a completed model export and its fidelity independently of the job's success count.</summary>
    internal Action<ModelExportResult>? ExportCompleted { get; }
    /// <summary>Gets or sets an independent completion-observer failure without reclassifying a committed export.</summary>
    /// <remarks>The serialized operation resets this before execution; its caller reports it after the job retires.</remarks>
    internal Exception? ExportObserverFailure { get; set; }
    /// <summary>Gets the texture input, or null for a model item.</summary>
    internal ModelTextureExportRequest? Texture { get; }
    /// <summary>Gets the optional worker-thread failure observer; it must not touch native controls.</summary>
    internal Action<Exception>? ReportFailure { get; }
}
