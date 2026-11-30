using System.Buffers.Binary;
using System.Globalization;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Scene;
using AweMultitool.Core.Localization;
using AweMultitool.Core.Operations;
using AweMultitool.Core.Presentation.Maps;
using AweMultitool.Core.Presentation.Scenes;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Localization;

namespace AweMultitool.Tests.Core.Presentation.Scenes;

/// <summary>Checks room facts, capped authored missing-art names and localization without replacing the map's occurrence identity.</summary>
public sealed class SceneDetailsPresentationTests
{
    /// <summary>Container counts and resolved/missing layers retain their existing meaning independently of art-name diagnostics.</summary>
    [Fact]
    public void ContainerScenePreservesConditionalFactsAndExistingDomain()
    {
        var records = Enumerable.Range(0, 3).Select(index => new SceneRecord
        {
            Code = "2DOB",
            Version = 17,
            Offset = index * 50,
            Length = 50,
            ExtraBlocks = 0,
            Data = new byte[50]
        }).ToArray();
        var source = new SceneDocument
        {
            Name = "room",
            Generation = SceneGeneration.Generation2,
            SelfPath = "",
            Records = records,
            HasTerminator = false,
            BytesConsumed = 150,
            Length = 150
        };
        var composite = new SceneComposite
        {
            Image = new CanvasImage(3, 2, 32, new byte[24]),
            HasBackground = true,
            Placements = records.Select((record, index) => new ScenePlacement
            {
                Body = Assert.IsType<SceneBody>(SceneBody.TryParse(record)),
                X = 0,
                Y = 0,
                Width = 1,
                Height = 1,
                Resolved = index == 0
            }).ToArray()
        };
        var render = Render(source, composite, []);
        var map = Map(render);
        var document = SceneDetailsPresentation.Create(render, map.Domain);
        var facts = Values(document.Facts);

        Assert.Equal("2 (container art)", facts["Generation"]);
        Assert.Equal("3", facts["Records"]);
        Assert.Equal("3 × 2", facts["Room"]);
        Assert.Equal("yes", facts["Background"]);
        Assert.Equal("1", facts["Layers drawn"]);
        Assert.Equal("2", facts["Layers missing art"]);
        Assert.Equal("1,234", facts["Canvases in container"]);
        Assert.Same(map.Domain, document.Domain);
        Assert.Null(document.Target);
        Assert.Null(document.Note);
        Assert.Empty(document.Sections);
    }

    /// <summary>The real generation-three parser's terminal state governs the note; an empty room does not invent layer targets or container fields.</summary>
    /// <param name="complete">Whether the serialized scene contains its required DONE sentinel.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ParsedEmptyLooseSceneSuppressesBackdropProbeAndReportsTruncation(bool complete)
    {
        var render = EmptyRender(complete, ["Background", "BACKGROUND", "background"]);
        var map = Map(render);
        var document = SceneDetailsPresentation.Create(render, map.Domain);
        var facts = Values(document.Facts);

        Assert.Equal("3 (loose art)", facts["Generation"]);
        Assert.Equal("1", facts["Records"]);
        Assert.Equal("none", facts["Background"]);
        Assert.Equal("0", facts["Layers drawn"]);
        Assert.DoesNotContain("Layers missing art", facts.Keys);
        Assert.DoesNotContain("Canvases in container", facts.Keys);
        Assert.Empty(document.Sections);
        Assert.Equal(0, document.Domain.TargetCount);
        Assert.Same(map.Domain, document.Domain);
        Assert.Null(document.Target);
        if (complete) Assert.Null(document.Note);
        else Assert.Contains("some records were left unread", Assert.IsType<DocumentText>(document.Note).Resolve(Strings()), StringComparison.Ordinal);
    }

    /// <summary>Only real missing names count toward the limit; repeated names and source punctuation are copied without localization or deduplication.</summary>
    [Fact]
    public void MissingNamesAreCappedAfterBackdropSuppressionAndResolveWithoutRecomposition()
    {
        var names = Enumerable.Range(0, 26).Select(index => $"Art\\piece {{{index}}}.tga").ToList();
        names[1] = names[0];
        names.Insert(0, "BACKGROUND");
        names.Insert(10, "Background");
        var render = EmptyRender(false, names);
        var map = Map(render);
        var document = SceneDetailsPresentation.Create(render, map.Domain);
        var section = Assert.Single(document.Sections);
        var expected = names.Where(name => !string.Equals(name, "background", StringComparison.OrdinalIgnoreCase)).Take(24).ToArray();
        names.Clear();

        Assert.Empty(section.Properties);
        Assert.Equal(25, section.Lines.Count);
        Assert.Equal(expected, section.Lines.Take(24).Select(line => line.Resolve(Strings())));
        Assert.Equal(expected, section.Lines.Take(24).Select(line => line.Resolve(Strings(true))));
        Assert.Equal("+2 more", section.Lines[24].Resolve(Strings()));
        Assert.NotEqual(section.Lines[24].Resolve(Strings()), section.Lines[24].Resolve(Strings(true)));
        Assert.NotEqual(section.Title.Resolve(Strings()), section.Title.Resolve(Strings(true)));
        Assert.Equal(render.Entry.Stem, document.Title.Resolve(Strings(true)));
        Assert.Equal(render.Entry.RelativePath, document.Caption!.Resolve(Strings(true)));
        Assert.NotEqual(document.Note!.Resolve(Strings()), document.Note.Resolve(Strings(true)));
        Assert.Same(map.Domain, document.Domain);
    }

    /// <summary>Creates the existing short generation-three camera layout and optionally its terminal sentinel.</summary>
    private static SceneRender EmptyRender(bool complete, IReadOnlyList<string> missing)
    {
        const int preamble = 260;
        const int camera = 4170;
        var data = new byte[preamble + camera + (complete ? 4 : 0)];
        "NECS"u8.CopyTo(data);
        "RMAC"u8.CopyTo(data.AsSpan(preamble));
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(preamble + 4), 20);
        if (complete) "ENOD"u8.CopyTo(data.AsSpan(preamble + camera));
        return Render(SceneFile.Parse(data, "empty.sb4"), new SceneComposite
        {
            Image = new CanvasImage(3, 2, 32, new byte[24]),
            HasBackground = false,
            Placements = []
        }, missing);
    }

    /// <summary>Creates a portable retained render with invariant source labels and no filesystem access.</summary>
    private static SceneRender Render(SceneDocument source, SceneComposite composite, IReadOnlyList<string> missing)
        => new(new SceneEntry
        {
            Path = "room.sb4",
            Stem = "Room {authored}",
            RelativePath = "Scenes\\Room {authored}.sb4",
            Generation = source.Generation
        }, "source", source, composite, missing, 1234, new SceneCompositorOptions());

    /// <summary>Uses the actual map adapter to retain its body occurrence mapping, including a zero-target room.</summary>
    private static SceneMapPresentation Map(SceneRender render) => new(render.Document, render.Composite,
        new object(), 7, render.Entry, render.Entry.RelativePath);

    /// <summary>Resolves displayed facts through the real embedded English catalog.</summary>
    private static Dictionary<string, string> Values(IEnumerable<DocumentProperty> properties)
    {
        var catalog = Strings();
        return properties.ToDictionary(property => property.Name.Resolve(catalog), property => property.Value.Resolve(catalog));
    }

    /// <summary>Creates an English or pseudo-localized catalog without mutating the retained document.</summary>
    private static IStringCatalog Strings(bool pseudo = false) => AppStrings.Create(CultureInfo.GetCultureInfo("en-US"), pseudo);
}
