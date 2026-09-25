// SPDX-License-Identifier: 0BSD
using System.Globalization;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Gen4;
using AweMultitool.Core.Localization;
using AweMultitool.Core.Presentation.Scripts;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Localization;

namespace AweMultitool.Tests.Core.Presentation;

/// <summary>Checks exact generation-4 file/row identities and bounded native details without inventing script behavior.</summary>
public sealed class Gen4TextPresentationTests
{
    /// <summary>Equal names, duplicate definition keys and even wrappers around the same parsed content retain separate targets.</summary>
    [Fact]
    public void DuplicateNamesKeysAndSourcesHaveDistinctStableOccurrenceTargets()
    {
        var definition = DefFile.ParseText("Caption=first\nCAPTION=last\n", "same.def");
        var first = new Gen4TextSource("one/same.def", definition);
        var second = new Gen4TextSource("two/same.def", definition);
        var samePath = new Gen4TextSource(first.Path, definition);
        var sources = new List<Gen4TextSource> { first, second, samePath };
        var identity = new object();
        var presentation = new Gen4TextPresentation(sources, identity, 3);
        sources.Clear();
        Assert.Equal(9, presentation.Domain.TargetCount);
        Assert.Same(identity, presentation.Domain.SourceIdentity);
        Assert.Equal(3, presentation.Domain.SourceGeneration);
        Assert.Equal([0, 3, 6], new[] { first, second, samePath }.Select(source => presentation.File(source).Target!.OccurrenceIndex));
        Assert.Equal(1, presentation.Item(first, 0).Target!.OccurrenceIndex);
        Assert.Equal(2, presentation.Item(first, 1).Target!.OccurrenceIndex);
        Assert.NotEqual(presentation.Item(first, 0).Target, presentation.Item(second, 0).Target);
        Assert.NotEqual(presentation.Item(first, 0).Target, presentation.Item(first, 1).Target);
        Assert.Equal(presentation.Item(first, 0).Target, presentation.Item(first, 0).Target);
        var nextGeneration = new Gen4TextPresentation([first], identity, 4);
        var rebound = new Gen4TextPresentation([first], identity, 3);
        Assert.NotEqual(presentation.File(first).Target, nextGeneration.File(first).Target);
        Assert.NotEqual(presentation.File(first).Target, rebound.File(first).Target);
        Assert.Throws<ArgumentException>(() => presentation.File(new Gen4TextSource(first.Path, definition)));
        Assert.Throws<ArgumentOutOfRangeException>(() => presentation.Item(first, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => presentation.Item(first, 2));
        Assert.Throws<ArgumentException>(() => new Gen4TextPresentation([first, first], identity, 3));
    }

    /// <summary>Definition details preserve authored order while separately showing the existing case-insensitive last-assignment result.</summary>
    [Fact]
    public void DefinitionRowsRemainAuthoredAndResolvedValuesAreExplicitlySeparate()
    {
        var source = new Gen4TextSource("definitions/{same}.def",
            DefFile.ParseText("\n Caption = first café \nOther=x\nCAPTION=last €\n=empty key", "{same}.def"));
        var presentation = new Gen4TextPresentation([source], new object(), 0);
        var file = presentation.File(source);
        var section = Assert.Single(file.Sections);
        Assert.Equal("{same}.def", file.Title.Resolve(Strings()));
        Assert.Equal("Entity definition", file.Caption!.Resolve(Strings()));
        Assert.Equal("4", Value(file.Facts, "Authored property rows"));
        Assert.Equal("3", Value(file.Facts, "Resolved keys"));
        Assert.Equal("Resolved properties (last assignment wins; keys ignore case)", section.Title.Resolve(Strings()));
        Assert.Equal(["Caption", "Other", ""], section.Properties.Select(property => property.Name.Resolve(Strings())));
        Assert.Equal(["last €", "x", "empty key"], section.Properties.Select(property => property.Value.Resolve(Strings())));
        Assert.Null(file.Text);
        Assert.Empty(file.Properties);
        var first = presentation.Item(source, 0);
        var last = presentation.Item(source, 2);
        Assert.Equal("Caption", Value(first.Properties, "Key"));
        Assert.Equal("first café", Value(first.Properties, "Authored value"));
        Assert.Equal("last €", Value(first.Properties, "Resolved value (last assignment wins)"));
        Assert.Equal("CAPTION", Value(last.Properties, "Key"));
        Assert.Equal("last €", Value(last.Properties, "Authored value"));
        Assert.Equal("0", Value(first.Facts, "Authored property row index"));
        Assert.Equal("2", Value(last.Facts, "Authored property row index"));
        Assert.Equal("", Value(presentation.Item(source, 3).Properties, "Key"));
        Assert.Empty(first.Links);
        Assert.Empty(first.Incoming);
    }

    /// <summary>Script indices refer to parsed nonblank rows and repeated text never substitutes for exact row identity.</summary>
    [Fact]
    public void ScriptsPreserveRawLinesTokensLabelsAndParsedIndexMeaning()
    {
        var source = new Gen4TextSource("scripts/same.txt", Gen4ScriptFile.ParseText(
            "\r\n \t\n  *Start\tlabel\r\n\n \tPrInT \"café €\"  \r\n \tPrInT \"café €\"  \r\n", "same.txt"));
        var presentation = new Gen4TextPresentation([source], new object(), 0);
        var file = presentation.File(source);
        Assert.Equal("Generation-4 script", file.Caption!.Resolve(Strings()));
        Assert.Equal("3", Value(file.Facts, "Parsed nonblank rows"));
        Assert.Null(file.Text);
        Assert.Empty(file.Properties);
        Assert.Empty(file.Sections);
        var label = presentation.Item(source, 0);
        Assert.Equal("0", Value(label.Facts, "Parsed nonblank row index"));
        Assert.Equal("Label", Value(label.Facts, "Row kind"));
        Assert.Equal("None", Value(label.Facts, "Verb"));
        Assert.Equal("  *Start\tlabel", label.Text!.Resolve(Strings()));
        Assert.Equal(["*Start", "label"], label.Properties.Select(property => property.Value.Resolve(Strings())));
        var command = presentation.Item(source, 1);
        Assert.Equal("1", Value(command.Facts, "Parsed nonblank row index"));
        Assert.Equal("PrInT", Value(command.Facts, "Verb"));
        Assert.Equal("Non-label row", Value(command.Facts, "Row kind"));
        Assert.Equal(" \tPrInT \"café €\"  ", command.Text!.Resolve(Strings()));
        Assert.Equal(["PrInT", "\"café", "€\""], command.Properties.Select(property => property.Value.Resolve(Strings())));
        Assert.Equal(["Token 0", "Token 1", "Token 2"], command.Properties.Select(property => property.Name.Resolve(Strings())));
        Assert.Equal("Row indices refer to parsed nonblank rows, not physical source line numbers.", command.Note!.Resolve(Strings()));
        Assert.Equal(command.Text.Resolve(Strings()), presentation.Item(source, 2).Text!.Resolve(Strings()));
        Assert.NotEqual(command.Target, presentation.Item(source, 2).Target);
        Assert.Empty(command.Links);
        Assert.Empty(command.Incoming);
    }

    /// <summary>Display-language changes update captions and guidance without modifying raw source text, token values or target identities.</summary>
    [Fact]
    public void LocalizationLeavesSourceDataAndIdentifiersUnchanged()
    {
        var source = new Gen4TextSource("scripts/{original}.txt", Gen4ScriptFile.ParseText("print café € {1}", "{original}.txt"));
        var presentation = new Gen4TextPresentation([source], new object(), 8);
        var file = presentation.File(source);
        var detail = presentation.Item(source, 0);
        var english = Strings();
        var pseudo = Strings(pseudo: true);
        Assert.Equal(file.Title.Resolve(english), file.Title.Resolve(pseudo));
        Assert.NotEqual(file.Caption!.Resolve(english), file.Caption.Resolve(pseudo));
        Assert.NotEqual(detail.Title.Resolve(english), detail.Title.Resolve(pseudo));
        Assert.NotEqual(detail.Note!.Resolve(english), detail.Note.Resolve(pseudo));
        Assert.Equal(detail.Text!.Resolve(english), detail.Text.Resolve(pseudo));
        Assert.Equal(detail.Caption!.Resolve(english), detail.Caption.Resolve(pseudo));
        Assert.All(detail.Properties, property => Assert.Equal(property.Value.Resolve(english), property.Value.Resolve(pseudo)));
        Assert.Equal(source.Path, detail.Facts[0].Value.Resolve(pseudo));
        Assert.Equal("0", detail.Facts[1].Value.Resolve(pseudo));
        Assert.Same(presentation.Domain, detail.Domain);
        Assert.Same(detail.Domain, detail.Target!.Domain);
    }

    /// <summary>Empty inputs and prose preserve their actual classification without pretending that text executes as a script.</summary>
    [Fact]
    public void EmptyAndProseSourcesHaveNoInventedRowsOrSemantics()
    {
        var empty = new Gen4TextSource("empty.txt", Gen4ScriptFile.ParseText("\r\n\t ", "empty.txt"));
        var prose = new Gen4TextSource("readme.txt", Gen4ScriptFile.ParseText("Unrecognized prose.", "readme.txt"));
        var definition = new Gen4TextSource("empty.def", DefFile.ParseText("", "empty.def"));
        var presentation = new Gen4TextPresentation([empty, prose, definition], new object(), 0);
        Assert.Equal("Empty script", presentation.File(empty).Caption!.Resolve(Strings()));
        Assert.Equal("Generation-4 text", presentation.File(prose).Caption!.Resolve(Strings()));
        Assert.Equal("0", Value(presentation.File(empty).Facts, "Parsed nonblank rows"));
        Assert.Equal("Unrecognized", Value(presentation.Item(prose, 0).Facts, "Verb"));
        Assert.Empty(Assert.Single(presentation.File(definition).Sections).Properties);
        Assert.Throws<ArgumentOutOfRangeException>(() => presentation.Item(empty, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => presentation.Item(definition, 0));
        Assert.Equal(0, new Gen4TextPresentation([], new object(), 0).Domain.TargetCount);
    }

    /// <summary>Details use the shared aggregate row ceiling rather than constructing unbounded properties or truncated documents.</summary>
    [Fact]
    public void ExcessiveTokenDetailsFailWhileTheBoundedFileSummaryRemainsAvailable()
    {
        var raw = "print " + string.Join(' ', Enumerable.Repeat("argument", StructuredDocument.MaximumRows));
        var source = new Gen4TextSource("large.txt", Gen4ScriptFile.ParseText(raw, "large.txt"));
        var presentation = new Gen4TextPresentation([source], new object(), 0);
        Assert.Equal("1", Value(presentation.File(source).Facts, "Parsed nonblank rows"));
        Assert.Null(presentation.File(source).Text);
        Assert.Throws<ArgumentOutOfRangeException>(() => presentation.Item(source, 0));
    }

    /// <summary>Finds a uniquely named fact in the real English presentation.</summary>
    /// <param name="rows">The bounded document row group.</param>
    /// <param name="name">The independently expected English caption.</param>
    /// <returns>The exact displayed value.</returns>
    private static string Value(IEnumerable<DocumentProperty> rows, string name) =>
        Assert.Single(rows, row => row.Name.Resolve(Strings()) == name).Value.Resolve(Strings());

    /// <summary>Loads distributed application resources, exercising missing-key and pseudo-localization behavior.</summary>
    /// <param name="pseudo">Whether to expand localized display strings.</param>
    /// <returns>The real application catalog.</returns>
    private static IStringCatalog Strings(bool pseudo = false) =>
        AppStrings.Create(CultureInfo.GetCultureInfo("en-US"), pseudo);
}
