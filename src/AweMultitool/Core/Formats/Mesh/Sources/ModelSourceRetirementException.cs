// SPDX-License-Identifier: 0BSD
using System.Diagnostics.CodeAnalysis;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Reports unfinished model cleanup while preserving the exact owner needed to retry it safely.</summary>
/// <remarks>The caller must retain this exception or its owner until an explicit disposal attempt succeeds.
/// Original source prerequisites remain owned behind their unfinished readers and caches; inspecting or catching
/// the exception does not release them. A successful later retry does not erase the original failure.</remarks>
[SuppressMessage("Roslynator", "RCS1194:Implement exception constructors.",
    Justification = "Every instance must retain the exact unfinished input owner and cleanup failure; general constructors cannot preserve that contract.")]
public sealed class ModelSourceRetirementException : IOException
{
    /// <summary>Retains the failed cleanup owner and both execution and retirement failures when applicable.</summary>
    /// <param name="message">The operation context describing the unfinished retirement.</param>
    /// <param name="retainedInputOwner">The original ordered input owner whose disposal must be retried.</param>
    /// <param name="cleanupFailure">The cleanup failure that left the owner unfinished.</param>
    /// <param name="executionFailure">An earlier execution failure, or null when only cleanup failed.</param>
    /// <exception cref="ArgumentNullException">The retained owner or cleanup failure is null.</exception>
    public ModelSourceRetirementException(string message, IAsyncDisposable retainedInputOwner,
        Exception cleanupFailure, Exception? executionFailure = null)
        : base(message, RetainedFailure(cleanupFailure, executionFailure))
    {
        ArgumentNullException.ThrowIfNull(retainedInputOwner);
        RetainedInputOwner = retainedInputOwner;
    }

    /// <summary>The exact unfinished input owner; retry disposal explicitly before releasing its original source prerequisites.</summary>
    public IAsyncDisposable RetainedInputOwner { get; }

    /// <summary>Preserves each original failure without replacing it with a later retry result.</summary>
    /// <param name="cleanupFailure">The required failed retirement.</param>
    /// <param name="executionFailure">The optional earlier operation failure.</param>
    /// <returns>The original cleanup exception, or both original exceptions in execution and cleanup order.</returns>
    private static Exception RetainedFailure(Exception cleanupFailure, Exception? executionFailure)
    {
        ArgumentNullException.ThrowIfNull(cleanupFailure);
        return executionFailure is null ? cleanupFailure : new AggregateException(executionFailure, cleanupFailure);
    }
}
