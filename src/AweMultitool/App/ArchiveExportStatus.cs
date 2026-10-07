using AweMultitool.Core.Operations;
using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.WinUI.Operations;

namespace AweMultitool;

/// <summary>Supplies Archive's existing captions and failure details to the common export presenter.</summary>
internal static class ArchiveExportStatus
{
    /// <summary>Captures the original cabinet label independently of later source navigation.</summary>
    /// <param name="sourceName">The display name of the source retained by the admitted job.</param>
    /// <returns>Pure display formatters; processing and native lifetime remain shared.</returns>
    internal static ExportStatusText<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>> Create(string sourceName) => new(
        planned => DocumentText.Resource("Archive.ExportProgress", sourceName, 0, planned, 0),
        progress => DocumentText.Resource("Archive.ExportProgress", sourceName, progress.WrittenCount,
            progress.PlannedCount, progress.ConfirmedCount - progress.WrittenCount),
        (result, planned) => Terminal(sourceName, result, planned));

    /// <summary>Retains successful files and shows the original first five relative-path/error pairs in source order.</summary>
    /// <param name="sourceName">The captured cabinet label.</param>
    /// <param name="result">The complete typed job result, returned after input retirement.</param>
    /// <param name="planned">The original checked occurrence count.</param>
    /// <returns>A live-localized terminal caption, or the original execution/retirement error text.</returns>
    private static DocumentText Terminal(string sourceName,
        OperationJobResult<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>> result, int planned)
    {
        var error = result.ExecutionFailure ?? result.CancellationFailure ?? result.CleanupFailure;
        if (error is not null && result.Outcome == OperationJobOutcome.Faulted)
            return DocumentText.Raw(error.Message);
        if (result.Outcome == OperationJobOutcome.Canceled)
            return DocumentText.Resource("Archive.ExportCanceled");
        var written = result.Results.Count(item => item.Result.Value is not null);
        var failures = result.Results.Where(item => item.Result.Failure is not null);
        var failureCount = result.Results.Count(item => item.Result.Failure is not null);
        if (failureCount == 0)
            return DocumentText.Resource("Archive.ExportProgress", sourceName, written, planned, 0);
        var details = string.Join("\n", failures.Take(5)
            .Select(item => item.Input.Reference.Path + ": " + item.Result.Failure!.Message));
        return DocumentText.Resource("Archive.ExportFailures", sourceName, written, planned, failureCount, details);
    }
}
