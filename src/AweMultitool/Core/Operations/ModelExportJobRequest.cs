namespace AweMultitool.Core.Operations;

/// <summary>Retains a model export and an optional batch failure observer for the shared job presenter.</summary>
/// <param name="Export">The captured prepared input or source recipe and output plan.</param>
/// <param name="ReportFailure">A synchronous worker-thread observer that records an individual failure and allows later items to run. Null preserves selected-export exception behavior.</param>
internal sealed record ModelExportJobRequest(ModelExportRequest Export, Action<Exception>? ReportFailure = null);
