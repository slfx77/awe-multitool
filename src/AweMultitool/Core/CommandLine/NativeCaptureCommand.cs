using AweMultitool.Core.Formats.Mesh.Sources;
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

    /// <summary>Copies an explicit outfit and its original companion root into an already captured command recipe.</summary>
    /// <param name="sourceOptions">Existing, application-quoted shape or animation switches, unchanged when no outfit is selected.</param>
    /// <param name="sourceRoot">The declared folder that owns the base, outfit and any selected animation.</param>
    /// <param name="readerOptions">The captured reader choices used to prepare this exact preview.</param>
    /// <returns>Command switches with literal source identity; no input is opened and no setting is changed.</returns>
    /// <exception cref="ArgumentException">An outfit, required root or explicitly supplied occurrence is blank, or an occurrence has no outfit.</exception>
    /// <exception cref="ArgumentNullException">The captured reader choices are null.</exception>
    /// <remarks>Animation remains in the existing capture switches. Source occurrence support is validated by the command's source adapter.</remarks>
    internal static string? AppendOutfitOptions(string? sourceOptions, string sourceRoot,
        IReadOnlyDictionary<string, string> readerOptions)
    {
        ArgumentNullException.ThrowIfNull(readerOptions);
        var hasOccurrence = readerOptions.TryGetValue(GrannyModelSourceOptions.BfbbOutfitOccurrenceOption, out var occurrence);
        if (!readerOptions.TryGetValue(GrannyModelSourceOptions.BfbbOutfitSourceOption, out var outfit))
        {
            if (hasOccurrence)
                throw new ArgumentException("An outfit occurrence requires its captured outfit source.", nameof(readerOptions));
            return sourceOptions;
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(outfit);
        var options = "--source-root " + PowerShellCommandText.QuoteLiteral(sourceRoot) +
            " --bfbb-outfit-source " + PowerShellCommandText.QuoteLiteral(outfit);
        if (hasOccurrence)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(occurrence);
            options += " --bfbb-outfit-occurrence " + PowerShellCommandText.QuoteLiteral(occurrence);
        }
        return string.IsNullOrWhiteSpace(sourceOptions) ? options : sourceOptions.Trim() + " " + options;
    }

    /// <summary>Rejects a missing source before publishing a capture recipe for an adopted preview.</summary>
    /// <param name="source">The source path from AWE's preparation input.</param>
    /// <returns>The unchanged source path.</returns>
    private static string RequireSource(string source)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        return source;
    }
}
