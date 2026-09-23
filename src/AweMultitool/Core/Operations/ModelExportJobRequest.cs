namespace AweMultitool.Core.Operations;

/// <summary>Retains one model or texture export and an optional failure observer for the same shared job presenter.</summary>
internal sealed class ModelExportJobRequest
{
    /// <summary>Captures a model export without starting its preparation or writing.</summary>
    /// <param name="export">The prepared model or captured source recipe.</param>
    /// <param name="reportFailure">Optional synchronous worker-thread observer that records an individual failure and allows later items to run.</param>
    internal ModelExportJobRequest(ModelExportRequest export, Action<Exception>? reportFailure = null)
    {
        ArgumentNullException.ThrowIfNull(export);
        Export = export;
        ReportFailure = reportFailure;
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

    /// <summary>Gets the model input, or null for a texture item.</summary>
    internal ModelExportRequest? Export { get; }
    /// <summary>Gets the texture input, or null for a model item.</summary>
    internal ModelTextureExportRequest? Texture { get; }
    /// <summary>Gets the optional worker-thread failure observer; it must not touch native controls.</summary>
    internal Action<Exception>? ReportFailure { get; }
}
