// SPDX-License-Identifier: 0BSD
using System.Globalization;

namespace AweMultitool.Tests.CLI;

/// <summary>Fails the actual asynchronous archive JSON report while leaving both original failure identity and output observable.</summary>
internal sealed class FailingArchiveReportWriter : StringWriter
{
    private readonly IOException _failure;

    /// <summary>Captures one exact ordinary report failure without taking ownership of another output channel.</summary>
    /// <param name="failure">The exception raised by the command's complete JSON write.</param>
    internal FailingArchiveReportWriter(IOException failure) : base(CultureInfo.InvariantCulture) => _failure = failure;

    /// <summary>Counts complete JSON writes, independently of retained source cleanup.</summary>
    internal int Writes { get; private set; }

    /// <summary>Fails before publishing any report text.</summary>
    /// <param name="value">The complete report that remains unpublished.</param>
    /// <returns>A faulted task retaining the supplied ordinary I/O failure.</returns>
    public override Task WriteLineAsync(string? value)
    {
        Writes++;
        return Task.FromException(_failure);
    }
}
