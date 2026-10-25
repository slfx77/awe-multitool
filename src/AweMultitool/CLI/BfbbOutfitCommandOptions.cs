// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Localization;
using Slfx77.Multitool.Core.Localization;
using System.CommandLine;
using System.Collections.ObjectModel;
using AweMultitool.Core.Formats.Mesh.Sources;

namespace AweMultitool.CLI;

/// <summary>Shares explicit retained-source BFBB outfit registration between model workflows and native capture.</summary>
internal sealed class BfbbOutfitCommandOptions
{
    private static readonly IStringCatalog Strings = AppStrings.Create();

    private readonly Option<string> _source = new("--bfbb-outfit-source")
    {
        Description = Strings.GetString("Cli.BfbbOutfitOptions.Source.Description"),
        Arity = ArgumentArity.ExactlyOne
    };
    private readonly Option<string> _occurrence = new("--bfbb-outfit-occurrence")
    {
        Description = Strings.GetString("Cli.BfbbOutfitOptions.Occurrence.Description"),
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
                result.AddError(Strings.GetString("Cli.BfbbOutfitOptions.BfbbOutfitOccurrenceRequiresBfbbOutfitSource"));
            }
            if (source is { Implicit: false, Tokens.Count: 1 } && string.IsNullOrWhiteSpace(source.Tokens[0].Value))
            {
                result.AddError(Strings.GetString("Cli.BfbbOutfitOptions.BfbbOutfitSourceRequiresANonblankRetained"));
            }
            if (occurrence is { Implicit: false, Tokens.Count: 1 } && string.IsNullOrWhiteSpace(occurrence.Tokens[0].Value))
            {
                result.AddError(Strings.GetString("Cli.BfbbOutfitOptions.BfbbOutfitOccurrenceRequiresANonblankExact"));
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
