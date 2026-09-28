// SPDX-License-Identifier: 0BSD
using System.Collections;
using AweMultitool.Core.Formats.Scene;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Cancels deterministically after the exporter has published its first source record.</summary>
/// <param name="first">The occurrence whose complete output must survive cancellation.</param>
/// <param name="second">The occurrence whose output must never be attempted.</param>
/// <param name="cancellation">The operation's controlled cancellation source.</param>
internal sealed class SceneGridCancellationRecords(
    SceneRecord first, SceneRecord second, CancellationTokenSource cancellation) : IReadOnlyList<SceneRecord>
{
    /// <summary>Gets the two independent source records.</summary>
    public int Count => 2;

    /// <summary>Reads the exact occurrence without changing cancellation state.</summary>
    /// <param name="index">Zero for the first occurrence or one for the second.</param>
    /// <returns>The selected source record.</returns>
    public SceneRecord this[int index] => index switch
    {
        0 => first,
        1 => second,
        _ => throw new ArgumentOutOfRangeException(nameof(index))
    };

    /// <summary>Triggers cancellation only when iteration resumes after the first output completes.</summary>
    /// <returns>The two-record iterator.</returns>
    public IEnumerator<SceneRecord> GetEnumerator()
    {
        yield return first;
        cancellation.Cancel();
        yield return second;
    }

    /// <summary>Uses the same controlled sequence for nongeneric enumeration.</summary>
    /// <returns>The source-record iterator.</returns>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
