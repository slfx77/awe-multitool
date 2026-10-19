// SPDX-License-Identifier: 0BSD
using System.CommandLine;
using System.Collections.ObjectModel;
using AweMultitool.Core.Formats.Mesh.Sources;

namespace AweMultitool.CLI;

/// <summary>Shares explicit retained-source BFBB outfit registration between model workflows and native capture.</summary>
internal sealed class BfbbOutfitCommandOptions
{
    private readonly Option<string> _source = new("--bfbb-outfit-source")
    {
        Description = "Explicit retained-source BFBB outfit path or companion name; use ./ for an exact root file",
        Arity = ArgumentArity.ExactlyOne
    };
    private readonly Option<string> _occurrence = new("--bfbb-outfit-occurrence")
    {
        Description = "Exact occurrence token for the explicitly selected retained BFBB outfit",
        Arity = ArgumentArity.ExactlyOne
    };

    /// <summary>Registers the existing choices and preserves their arity and usage failures.</summary>
    /// <param name="command">The owning inspection, conversion or capture command.</param>
    internal BfbbOutfitCommandOptions(Command command)
    {
        ArgumentNullException.ThrowIfNull(command);
        command.Options.Add(_source);
        command.Options.Add(_occurrence);
        command.Validators.Add(result =>
        {
            var source = result.GetResult(_source);
            var occurrence = result.GetResult(_occurrence);
            if (occurrence is { Implicit: false } && source is not { Implicit: false })
            {
                result.AddError("--bfbb-outfit-occurrence requires --bfbb-outfit-source.");
            }
            if (source is { Implicit: false, Tokens.Count: 1 } && string.IsNullOrWhiteSpace(source.Tokens[0].Value))
            {
                result.AddError("--bfbb-outfit-source requires a nonblank retained source path or companion name.");
            }
            if (occurrence is { Implicit: false, Tokens.Count: 1 } && string.IsNullOrWhiteSpace(occurrence.Tokens[0].Value))
            {
                result.AddError("--bfbb-outfit-occurrence requires a nonblank exact occurrence token.");
            }
        });
    }

    /// <summary>Snapshots exact accepted strings without resolving or opening a source.</summary>
    /// <param name="parse">The successful parse belonging to the command that owns these option instances.</param>
    /// <returns>Immutable reader choices; omission remains the ordinary standalone-model appearance.</returns>
    internal IReadOnlyDictionary<string, string> Capture(ParseResult parse)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        if (parse.GetValue(_source) is { } source) { options.Add(GrannyModelSourceOptions.BfbbOutfitSourceOption, source); }
        if (parse.GetValue(_occurrence) is { } occurrence) { options.Add(GrannyModelSourceOptions.BfbbOutfitOccurrenceOption, occurrence); }
        return new ReadOnlyDictionary<string, string>(options);
    }
}
