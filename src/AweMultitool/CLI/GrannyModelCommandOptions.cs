// SPDX-License-Identifier: 0BSD
using System.CommandLine;
using System.Collections.ObjectModel;
using AweMultitool.Core.Operations;

namespace AweMultitool.CLI;

/// <summary>Registers explicit Granny animation and BFBB outfit choices for the existing model workflows.</summary>
internal sealed class GrannyModelCommandOptions
{
    /// <summary>An omitted choice remains distinct from an explicitly requested bind pose.</summary>
    private readonly Option<bool?> _ownAnimation = new("--granny-own-animation")
    {
        Description = "Explicit true or false to select a Granny model's own animation; omitted means bind pose",
        Arity = ArgumentArity.ExactlyOne
    };

    /// <summary>The source-owned clip name or exact root-relative path, retained without rewriting.</summary>
    private readonly Option<string> _animationSource = new("--granny-animation-source")
    {
        Description = "Retained source-relative Granny clip path or companion name; use ./ for an exact root file",
        Arity = ArgumentArity.ExactlyOne
    };

    /// <summary>The optional exact occurrence of the selected source-owned clip.</summary>
    private readonly Option<string> _animationOccurrence = new("--granny-animation-occurrence")
    {
        Description = "Exact occurrence token for the selected retained Granny animation source",
        Arity = ArgumentArity.ExactlyOne
    };

    private readonly BfbbOutfitCommandOptions _outfit;

    /// <summary>Adds the options and usage validation to one model command.</summary>
    /// <param name="command">The inspection or conversion command that owns these option instances.</param>
    internal GrannyModelCommandOptions(Command command)
    {
        command.Options.Add(_ownAnimation);
        command.Options.Add(_animationSource);
        command.Options.Add(_animationOccurrence);
        command.Validators.Add(result =>
        {
            // Command validators also run after arity or conversion failures. Inspect tokens and
            // option presence here; GetValue would throw instead of preserving those usage errors.
            var ownResult = result.GetResult(_ownAnimation);
            var sourceResult = result.GetResult(_animationSource);
            var occurrenceResult = result.GetResult(_animationOccurrence);
            if (ownResult is { Tokens.Count: 1 } && bool.TryParse(ownResult.Tokens[0].Value, out var own) && own &&
                sourceResult is { Implicit: false })
                result.AddError("--granny-own-animation true cannot be combined with --granny-animation-source.");
            if (occurrenceResult is { Implicit: false } && sourceResult is not { Implicit: false })
                result.AddError("--granny-animation-occurrence requires --granny-animation-source.");
        });
        _outfit = new BfbbOutfitCommandOptions(command);
    }

    /// <summary>Snapshots accepted choices without choosing an appearance, normalizing identity or opening a source.</summary>
    /// <param name="parse">A successful parse of the command owning these options.</param>
    /// <returns>Immutable reader choices with omitted and explicit false values preserved.</returns>
    internal IReadOnlyDictionary<string, string> Capture(ParseResult parse)
    {
        var animation = GrannyConversionSelection.CaptureOptions(parse.GetValue(_ownAnimation), parse.GetValue(_animationSource),
            parse.GetValue(_animationOccurrence));
        var outfit = _outfit.Capture(parse);
        if (outfit.Count == 0) return animation;
        var options = new Dictionary<string, string>(animation, StringComparer.Ordinal);
        foreach (var pair in outfit) { options.Add(pair.Key, pair.Value); }
        return new ReadOnlyDictionary<string, string>(options);
    }
}
