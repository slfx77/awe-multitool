// SPDX-License-Identifier: 0BSD
using System.Globalization;

namespace AweMultitool.Tests.CLI;

/// <summary>Requests caller cancellation only once a terminal package report begins, without altering its borrowed text channel.</summary>
internal sealed class CancelingPackageReportWriter : StringWriter
{
    private readonly CancellationTokenSource _cancellation;

    /// <summary>Captures the test-owned cancellation source without taking ownership of it.</summary>
    /// <param name="cancellation">The source canceled by the first report text.</param>
    internal CancelingPackageReportWriter(CancellationTokenSource cancellation) : base(CultureInfo.InvariantCulture) =>
        _cancellation = cancellation;

    /// <summary>Retains the text, then requests cancellation after the operation has returned its terminal outcome.</summary>
    /// <param name="value">The formatter's text fragment, retained unchanged.</param>
    public override void Write(string? value)
    {
        base.Write(value);
        _cancellation.Cancel();
    }
}
