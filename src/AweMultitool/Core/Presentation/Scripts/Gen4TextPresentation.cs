// SPDX-License-Identifier: 0BSD
using System.Globalization;
using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Inspection;

namespace AweMultitool.Core.Presentation.Scripts;

/// <summary>Maps original generation-4 text occurrences to bounded shared native detail documents.</summary>
/// <remarks>The parsed sources are borrowed immutable content. This adapter owns no input stream, source lease,
/// script execution, reference resolver or navigation history. Display labels and paths never define equality.</remarks>
internal sealed class Gen4TextPresentation
{
    private const string Prefix = "Scripts.Gen4.";
    private static readonly object Granularity = new();
    private readonly Dictionary<Gen4TextSource, (int Offset, int Count)> _sources = new(ReferenceEqualityComparer.Instance);

    /// <summary>Assigns each accepted file followed by its parsed rows a stable occurrence range for one source generation.</summary>
    /// <param name="sources">Parsed file occurrences in accepted catalog order; duplicate labels and paths are allowed.</param>
    /// <param name="sourceIdentity">The exact borrowed browser source marker.</param>
    /// <param name="generation">The nonnegative source generation.</param>
    /// <exception cref="ArgumentNullException">The source collection or source identity is null.</exception>
    /// <exception cref="ArgumentException">A source is null or the same source object occurs twice.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The generation is negative.</exception>
    /// <exception cref="OverflowException">The file and row occurrence count exceeds the signed integer identity domain.</exception>
    /// <remarks>Only file offsets and counts are copied, requiring O(files) auxiliary memory and time.
    /// Individual details use the shared aggregate row bound rather than copying full text into each file summary.</remarks>
    internal Gen4TextPresentation(IReadOnlyList<Gen4TextSource> sources, object sourceIdentity, long generation)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(sourceIdentity);
        ArgumentOutOfRangeException.ThrowIfNegative(generation);
        var occurrences = 0;
        foreach (var source in sources)
        {
            if (source is null) throw new ArgumentException("The source collection cannot contain null occurrences.", nameof(sources));
            var count = source.Definition?.Entries.Count ?? source.Script!.Lines.Count;
            _sources.Add(source, (occurrences, count));
            occurrences = checked(occurrences + count + 1);
        }
        Domain = new InspectionDomain(sourceIdentity, generation, new object(), this, Granularity, occurrences);
    }

    /// <summary>The exact source generation and file/parsed-row mapping used by every detail target.</summary>
    internal InspectionDomain Domain { get; }

    /// <summary>Shows file identity and parsed counts, plus explicitly last-wins resolved definition properties.</summary>
    /// <param name="source">The exact accepted file occurrence, not an equal-looking wrapper.</param>
    /// <returns>A file summary without a duplicate whole-file text buffer or invented script semantics.</returns>
    /// <exception cref="ArgumentException">The source is not part of this mapping.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Resolved definition rows exceed the shared document row budget.</exception>
    internal StructuredDocument File(Gen4TextSource source)
    {
        var target = Target(source, -1);
        if (source.Definition is { } definition)
            return new StructuredDocument(Domain, DocumentText.Raw(definition.Name), target,
                caption: DocumentText.Resource(Prefix + "DefinitionCaption"), facts:
                [
                    Row("Path", source.Path), Row("AuthoredRows", Number(definition.Entries.Count)),
                    Row("ResolvedKeys", Number(definition.Resolved.Count))
                ], sections:
                [new DocumentSection(DocumentText.Resource(Prefix + "ResolvedSection"),
                    definition.Resolved.Select(static property => new DocumentProperty(
                        DocumentText.Raw(property.Key), DocumentText.Raw(property.Value))))]);

        var script = source.Script!;
        var caption = script.IsRecognizedScript ? "ScriptCaption" : "ProseCaption";
        if (script.IsEmpty) caption = "EmptyCaption";
        return new StructuredDocument(Domain, DocumentText.Raw(script.Name), target,
            caption: DocumentText.Resource(Prefix + caption),
            facts: [Row("Path", source.Path), Row("ParsedRows", Number(script.Lines.Count))],
            note: DocumentText.Resource(Prefix + "IndexNote"));
    }

    /// <summary>Shows one authored definition entry or parsed nonblank script row with exact source text and tokens.</summary>
    /// <param name="source">The accepted file occurrence.</param>
    /// <param name="index">Zero-based parsed row index; script indices are not physical source line numbers.</param>
    /// <returns>A bounded detail document retaining this occurrence independently of duplicate keys or equal raw lines.</returns>
    /// <exception cref="ArgumentException">The source is not part of this mapping.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The row index is invalid or token details exceed the shared row budget.</exception>
    /// <exception cref="InvalidDataException">A parsed definition no longer contains its entry's resolved key.</exception>
    internal StructuredDocument Item(Gen4TextSource source, int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        var target = Target(source, index);
        if (source.Definition is { } definition)
        {
            var entry = definition.Entries[index];
            if (!definition.Resolved.TryGetValue(entry.Key, out var resolved))
                throw new InvalidDataException("The parsed definition does not contain its authored entry's resolved key.");
            return new StructuredDocument(Domain, DocumentText.Resource(Prefix + "PropertyTitle", Number(index)), target,
                caption: DocumentText.Raw(definition.Name),
                facts: [Row("Path", source.Path), Row("AuthoredIndex", Number(index))],
                properties: [Row("Key", entry.Key), Row("Value", entry.Value), Row("ResolvedValue", resolved)]);
        }

        var script = source.Script!;
        var line = script.Lines[index];
        return new StructuredDocument(Domain, DocumentText.Resource(Prefix + "ItemTitle", Number(index)), target,
            caption: DocumentText.Raw(script.Name), facts:
            [
                Row("Path", source.Path), Row("ParsedIndex", Number(index)),
                new DocumentProperty(DocumentText.Resource(Prefix + "RowKind"), DocumentText.Resource(Prefix + (line.IsLabel ? "Label" : "NonLabel"))),
                new DocumentProperty(DocumentText.Resource(Prefix + "Verb"), line.Verb is { } verb ? DocumentText.Raw(verb) : DocumentText.Resource(Prefix + "NoVerb")),
                Row("Tokens", Number(line.Tokens.Count))
            ], properties: line.Tokens.Select((token, ordinal) => new DocumentProperty(
                DocumentText.Resource(Prefix + "Token", Number(ordinal)), DocumentText.Raw(token))),
            text: DocumentText.Raw(line.Raw), note: DocumentText.Resource(Prefix + "IndexNote"));
    }

    /// <summary>Checks source reference identity and the original parsed-row range before creating a target.</summary>
    /// <param name="source">The exact accepted file occurrence.</param>
    /// <param name="index">A parsed row index, or -1 for its file summary.</param>
    /// <returns>The stable file or authored-row target within this exact mapping.</returns>
    /// <exception cref="ArgumentNullException">The source is null.</exception>
    /// <exception cref="ArgumentException">The source belongs to another accepted catalog.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The row index is outside the original parsed range.</exception>
    /// <exception cref="InvalidOperationException">The accepted parsed collection changed its row count.</exception>
    private InspectionTarget Target(Gen4TextSource source, int index)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!_sources.TryGetValue(source, out var occurrence))
            throw new ArgumentException("The source does not belong to this presentation.", nameof(source));
        if (index < -1 || index >= occurrence.Count) throw new ArgumentOutOfRangeException(nameof(index));
        var count = source.Definition?.Entries.Count ?? source.Script!.Lines.Count;
        if (count != occurrence.Count)
            throw new InvalidOperationException("The accepted parsed source changed its row count.");
        return new InspectionTarget(Domain, occurrence.Offset + index + 1);
    }

    /// <summary>Pairs a localized field label with invariant source text.</summary>
    /// <param name="key">The shared application caption suffix.</param>
    /// <param name="value">The source value, including original whitespace and case.</param>
    /// <returns>A copied immutable detail row.</returns>
    private static DocumentProperty Row(string key, string value) =>
        new(DocumentText.Resource(Prefix + key), DocumentText.Raw(value));

    /// <summary>Formats parsed indices and counts independently of the current display culture.</summary>
    /// <param name="value">The exact source index or count.</param>
    /// <returns>Invariant decimal digits.</returns>
    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
