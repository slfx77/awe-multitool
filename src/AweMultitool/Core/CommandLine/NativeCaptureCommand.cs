using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Core.CommandLine;

/// <summary>Retains the exact AWE source selection while Shared supplies current native render state.</summary>
/// <param name="source">The source that actually produced the prepared document.</param>
/// <param name="sourceOptions">Application-generated, already quoted shape, scenario, layer and animation switches.</param>
internal sealed class NativeCaptureCommand(string source, string? sourceOptions)
{
    private readonly string _source = RequireSource(source);
    private readonly string _options = string.IsNullOrWhiteSpace(sourceOptions) ? "" : " " + sourceOptions.Trim();

    /// <summary>Formats one PowerShell-safe native capture command without changing clipboard or source ownership.</summary>
    /// <param name="state">The exact acknowledged camera, dimensions, appearance and sampled animation.</param>
    /// <returns>A command retaining the selected source and invariant, versioned rendering settings.</returns>
    internal string Format(SceneCaptureState state) =>
        "capture " + PowerShellCommandText.QuoteLiteral(_source) + _options +
        " --renderer native --view-state " + PowerShellCommandText.QuoteLiteral(SceneCaptureStateJson.ToJson(state)) +
        " -o capture.png";

    /// <summary>Rejects a missing source before publishing a capture recipe for an adopted preview.</summary>
    /// <param name="source">The source path from AWE's preparation input.</param>
    /// <returns>The unchanged source path.</returns>
    private static string RequireSource(string source)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        return source;
    }
}
