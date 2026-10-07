using System.Globalization;

namespace AweMultitool.Tests.CLI;

/// <summary>Fails the first verbose success report after PNG publication, then retains subsequent error and summary text.</summary>
internal sealed class FailingCanvasReportWriter : StringWriter
{
    private Exception? _failure;

    /// <summary>Retains the exact test-owned console failure without changing the output encoding or later writes.</summary>
    /// <param name="failure">The one failure to throw from the first formatter write.</param>
    internal FailingCanvasReportWriter(Exception failure) : base(CultureInfo.InvariantCulture) => _failure = failure;

    /// <summary>Throws the original failure once, allowing the CLI's established error reporter to use the same writer.</summary>
    /// <param name="value">The formatter fragment, retained unchanged after the first failure.</param>
    public override void Write(string? value)
    {
        if (_failure is { } failure)
        {
            _failure = null;
            throw failure;
        }
        base.Write(value);
    }
}
