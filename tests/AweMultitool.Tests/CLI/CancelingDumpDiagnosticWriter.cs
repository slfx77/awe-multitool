// SPDX-License-Identifier: 0BSD
using System.Globalization;

namespace AweMultitool.Tests.CLI;

/// <summary>Requests caller cancellation when terminal dump diagnostics arrive, after source processing has already finished.</summary>
internal sealed class CancelingDumpDiagnosticWriter : StringWriter
{
    private readonly CancellationTokenSource _cancellation;

    /// <summary>Captures the test-owned cancellation source without taking ownership of it.</summary>
    /// <param name="cancellation">The source canceled by the first diagnostic line.</param>
    internal CancelingDumpDiagnosticWriter(CancellationTokenSource cancellation) : base(CultureInfo.InvariantCulture) =>
        _cancellation = cancellation;

    /// <summary>Retains a terminal diagnostic and then requests caller cancellation.</summary>
    /// <param name="value">The unmodified diagnostic text.</param>
    /// <returns>The ordinary borrowed-writer completion.</returns>
    public override Task WriteLineAsync(string? value)
    {
        var write = base.WriteLineAsync(value);
        _cancellation.Cancel();
        return write;
    }
}
