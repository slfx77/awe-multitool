using AweMultitool.Core.Browsing;

namespace AweMultitool.Core.Operations;

/// <summary>Contains either the unchanged committed export result or one expected item failure.</summary>
internal sealed class ArchiveExportItemResult
{
    /// <summary>Stores the mutually exclusive outcome selected by a checked factory.</summary>
    /// <param name="success">The original committed result, or null for failure.</param>
    /// <param name="failure">The original expected exception, or null for success.</param>
    private ArchiveExportItemResult(ArchiveExportResult? success, Exception? failure)
    {
        Success = success;
        Failure = failure;
    }

    /// <summary>The unchanged export identity, original path, committed destination, length and hash; null on failure.</summary>
    internal ArchiveExportResult? Success { get; }

    /// <summary>The original expected exception, including its message; null on success. Cancellation and unexpected faults propagate instead.</summary>
    internal Exception? Failure { get; }

    /// <summary>Creates a successful outcome without rewriting the service result.</summary>
    /// <param name="success">The completed original-byte export.</param>
    /// <returns>An outcome containing this exact result and no failure.</returns>
    /// <exception cref="ArgumentNullException">The success result is null.</exception>
    internal static ArchiveExportItemResult Succeeded(ArchiveExportResult success)
    {
        ArgumentNullException.ThrowIfNull(success);
        return new ArchiveExportItemResult(success, null);
    }

    /// <summary>Creates a failed outcome without replacing the caught exception or its message.</summary>
    /// <param name="failure">An expected item exception caught by the adapter.</param>
    /// <returns>An outcome containing this exact failure and no success.</returns>
    /// <exception cref="ArgumentNullException">The failure is null.</exception>
    internal static ArchiveExportItemResult Failed(Exception failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return new ArchiveExportItemResult(null, failure);
    }
}
