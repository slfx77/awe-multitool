// SPDX-License-Identifier: 0BSD
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Explicit Granny animation selection carried by the common GUI/CLI operation request.</summary>
public static class GrannyModelSourceOptions
{
    /// <summary>Boolean option selecting the model's own clip or clips; absent means the rest pose.</summary>
    public const string OwnAnimationOption = "granny-own-animation";
    /// <summary>One companion name or source-relative path, never authority to open an arbitrary filesystem path.</summary>
    public const string AnimationSourceOption = "granny-animation-source";
    /// <summary>Optional exact companion occurrence, required to disambiguate repeated archive paths.</summary>
    public const string AnimationOccurrenceOption = "granny-animation-occurrence";
    /// <summary>One explicitly selected BFBB outfit inside the retained source; qualified initial-appearance callers may supply the source default.</summary>
    public const string BfbbOutfitSourceOption = "bfbb-outfit-source";
    /// <summary>Exact occurrence token disambiguating repeated outfit paths in a retained archive/source.</summary>
    public const string BfbbOutfitOccurrenceOption = "bfbb-outfit-occurrence";

    /// <summary>Validates mutually exclusive selection without reading a model or guessing a neighboring animation.</summary>
    internal static bool OwnAnimation(ModelReadContext context)
    {
        var own = false;
        if (context.AppOptions.TryGetValue(OwnAnimationOption, out var text) && !bool.TryParse(text, out own))
            throw new ArgumentException("granny-own-animation must be true or false.", nameof(context));
        var external = context.AppOptions.ContainsKey(AnimationSourceOption);
        if (own && external)
            throw new ArgumentException("A Granny model cannot select its own animation and an external animation together.", nameof(context));
        if (!external && context.AppOptions.ContainsKey(AnimationOccurrenceOption))
            throw new ArgumentException("granny-animation-occurrence requires granny-animation-source.", nameof(context));
        return own;
    }

    /// <summary>Resolves an explicit animation through the caller's retained sources and preserves occurrence identity.</summary>
    /// <returns>The unique borrowed input, or null when no animation was requested.</returns>
    /// <exception cref="InvalidDataException">The explicit selection is missing or ambiguous.</exception>
    internal static ModelSourceItem? ResolveAnimation(ModelReadContext context, CancellationToken cancellationToken) =>
        ResolveCompanion(context, AnimationSourceOption, AnimationOccurrenceOption, "Granny animation", cancellationToken);

    /// <summary>Uses the existing bounded exact-occurrence selection for a declared Granny companion role.</summary>
    /// <param name="context">Borrowed retained source and resolver; no physical path authority is added.</param>
    /// <param name="sourceOption">The existing immutable source-relative choice key.</param>
    /// <param name="occurrenceOption">The optional exact occurrence key for repeated paths.</param>
    /// <param name="label">The concrete role used in bounded resolution failures.</param>
    /// <param name="cancellationToken">Cancellation propagated to retained-source enumeration.</param>
    /// <returns>The selected borrowed item, or null when the source option is absent.</returns>
    internal static ModelSourceItem? ResolveCompanion(ModelReadContext context, string sourceOption,
        string occurrenceOption, string label, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!context.AppOptions.TryGetValue(sourceOption, out var name)) return null;
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var matches = ResolveAsync(context, name, label, cancellationToken).AsTask().GetAwaiter().GetResult();
        cancellationToken.ThrowIfCancellationRequested();
        if (matches.Count > 256) throw new NotSupportedException($"{label} selection exceeds 256 matching occurrences.");
        context.AppOptions.TryGetValue(occurrenceOption, out var occurrence);
        ModelSourceItem? selected = null;
        foreach (var match in matches)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (occurrence is not null && match.Reference.OccurrenceId != occurrence) continue;
            if (selected is not null && selected.Reference != match.Reference)
                throw new InvalidDataException($"{label} '{name}' is ambiguous; supply its exact occurrence.");
            selected = match;
        }
        return selected ?? throw new InvalidDataException($"{label} '{name}' was not found in the retained source.");
    }

    /// <summary>Resolves exact source-root-relative paths, or delegates bare names to the existing companion policy.</summary>
    private static async ValueTask<IReadOnlyList<ModelSourceItem>> ResolveAsync(ModelReadContext context, string name, string label, CancellationToken token)
    {
        var normalized = AssetPath.Normalize(name);
        if (!name.Contains('/', StringComparison.Ordinal) && !name.Contains('\\', StringComparison.Ordinal))
            return await context.CompanionResolver(context.Item, normalized, token).ConfigureAwait(false);
        var separator = normalized.LastIndexOf('/');
        var folder = separator < 0 ? null : normalized[..separator];
        var matches = new List<ModelSourceItem>();
        await foreach (var entry in context.Item.Source.EnumerateAsync(folder, token).ConfigureAwait(false))
        {
            token.ThrowIfCancellationRequested();
            if (!context.Item.Source.PathComparer.Equals(entry.Reference.Path, normalized)) continue;
            if (matches.Count == 256) throw new NotSupportedException($"{label} selection exceeds 256 matching occurrences.");
            matches.Add(new ModelSourceItem(context.Item.Source, entry));
        }
        return matches;
    }

    /// <summary>Rejects Granny-only options on formats whose readers cannot honor the requested animation.</summary>
    internal static void RejectForOtherFormat(ModelReadContext context)
    {
        BfbbOutfitModelSource.RejectForOtherFormat(context);
        if (context.AppOptions.Keys.Any(IsOption))
            throw new ArgumentException("Granny animation options apply only to Granny model inputs.", nameof(context));
    }

    /// <summary>Identifies the complete bounded option family permitted by the application workflow overload.</summary>
    internal static bool IsOption(string key) => key is OwnAnimationOption or AnimationSourceOption or AnimationOccurrenceOption or
        BfbbOutfitSourceOption or BfbbOutfitOccurrenceOption;
}
