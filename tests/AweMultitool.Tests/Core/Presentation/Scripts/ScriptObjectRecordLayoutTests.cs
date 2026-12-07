using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Presentation.Scripts;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Inspection;
using Slfx77.Multitool.Core.Localization;

namespace AweMultitool.Tests.Core.Presentation.Scripts;

/// <summary>Checks how a script object's details are arranged as a record, with synthetic documents only.</summary>
public sealed class ScriptObjectRecordLayoutTests
{
    private static readonly JsonSerializerOptions FixtureJson = new() { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };
    private static readonly string[] AllSectionTitles = ["Properties", "Links", "Referenced by"];
    private static readonly string[] SyntheticSectionTitles = ["Fields", "Goes to", "Used by"];
    private static readonly string[] PropertyNames = ["ObjectTag", "Next", "Checksum"];
    private static readonly string[] PropertyValues = ["door", "landing", "0x0000002A"];
    private static readonly string[] LinkLabels = ["Next leads to landing", "Next names nothing"];

    /// <summary>Properties come first with the checksum row last, then outgoing links, then incoming references.</summary>
    [Fact]
    public void PropertiesComeFirstWithTheChecksumLastThenLinksThenIncoming()
    {
        var domain = Domain();
        var layout = ScriptObjectRecordLayout.Create(FullDocument(domain, new InspectionTarget(domain, 1),
            new InspectionTarget(domain, 2)), Strings());

        Assert.Equal("door", layout.Title);
        Assert.Equal("ZZZZ · unregistered · object #0 · level1.gam", layout.Caption);
        Assert.Equal(AllSectionTitles, layout.Sections.Select(section => section.Title).ToArray());

        // Authored properties keep their order and the checksum the presenter appends stays the last row.
        var properties = layout.Sections[0];
        Assert.Null(properties.Count);
        Assert.Equal(PropertyNames, properties.Rows.Select(row => row.Name).ToArray());
        Assert.Equal(PropertyValues, properties.Rows.Select(row => row.Value).ToArray());
        Assert.All(properties.Rows, row => Assert.Null(row.Target));
    }

    /// <summary>Every reference row is one unnamed sentence that carries the document's own target object, or none.</summary>
    [Fact]
    public void ReferenceRowsKeepTheirExactNavigationTargets()
    {
        var domain = Domain();
        var caller = new InspectionTarget(domain, 1);
        var destination = new InspectionTarget(domain, 2);
        var layout = ScriptObjectRecordLayout.Create(FullDocument(domain, caller, destination), Strings());

        var incoming = layout.Sections[2];
        Assert.Equal(1, incoming.Count);
        var incomingRow = Assert.Single(incoming.Rows);
        Assert.Equal(string.Empty, incomingRow.Name);
        Assert.Equal("guard points here through Next", incomingRow.Value);
        Assert.Same(caller, incomingRow.Target);

        var links = layout.Sections[1];
        Assert.Equal(2, links.Count);
        Assert.Equal(LinkLabels, links.Rows.Select(row => row.Value).ToArray());
        Assert.All(links.Rows, row => Assert.Equal(string.Empty, row.Name));
        Assert.Same(destination, links.Rows[0].Target);

        // A reference the catalog could not resolve stays a plain sentence and must not turn into a link.
        Assert.Null(links.Rows[1].Target);
    }

    /// <summary>A group without rows has no section, so the record shows no empty heading.</summary>
    [Fact]
    public void GroupsWithoutRowsHaveNoSection()
    {
        var domain = Domain();
        var strings = Strings();
        var target = new InspectionTarget(domain, 1);

        var bare = ScriptObjectRecordLayout.Create(new StructuredDocument(domain, DocumentText.Raw("bare")), strings);
        Assert.Equal("bare", bare.Title);
        Assert.Null(bare.Caption);
        Assert.Empty(bare.Sections);

        var onlyProperties = ScriptObjectRecordLayout.Create(new StructuredDocument(domain, DocumentText.Raw("lamp"),
            properties: [new DocumentProperty(DocumentText.Raw("ObjectTag"), DocumentText.Raw("lamp"))]), strings);
        Assert.Equal("Properties", Assert.Single(onlyProperties.Sections).Title);

        var onlyIncoming = ScriptObjectRecordLayout.Create(new StructuredDocument(domain, DocumentText.Raw("lamp"),
            incoming: [new DocumentReference(DocumentText.Raw("switch points here"), target)]), strings);
        Assert.Equal("Referenced by", Assert.Single(onlyIncoming.Sections).Title);

        var onlyLinks = ScriptObjectRecordLayout.Create(new StructuredDocument(domain, DocumentText.Raw("lamp"),
            links: [new DocumentReference(DocumentText.Raw("Next leads to switch"), target)]), strings);
        Assert.Equal("Links", Assert.Single(onlyLinks.Sections).Title);
    }

    /// <summary>Each heading comes from its own catalog key, so another display language changes all three.</summary>
    [Fact]
    public void HeadingsAreResolvedThroughTheirOwnCatalogKeys()
    {
        var domain = Domain();
        var synthetic = new StringCatalog(new Dictionary<string, IReadOnlyDictionary<string, string>>
        {
            ["en-US"] = new Dictionary<string, string>
            {
                [ScriptObjectRecordLayout.IncomingTitleKey] = "Used by",
                [ScriptObjectRecordLayout.LinksTitleKey] = "Goes to",
                [ScriptObjectRecordLayout.PropertiesTitleKey] = "Fields"
            }
        }, CultureInfo.GetCultureInfo("en-US"));

        var layout = ScriptObjectRecordLayout.Create(FullDocument(domain, new InspectionTarget(domain, 1),
            new InspectionTarget(domain, 2)), synthetic);

        Assert.Equal(SyntheticSectionTitles, layout.Sections.Select(section => section.Title).ToArray());
    }

    /// <summary>The application's own English catalog holds every text the object record adds.</summary>
    [Fact]
    public void TheApplicationCatalogHoldsTheRecordTexts()
    {
        var strings = Strings();

        Assert.Equal("Referenced by", strings.GetString(ScriptObjectRecordLayout.IncomingTitleKey));
        Assert.Equal("Links", strings.GetString(ScriptObjectRecordLayout.LinksTitleKey));
        Assert.Equal("Properties", strings.GetString(ScriptObjectRecordLayout.PropertiesTitleKey));
        Assert.Equal("Object details", strings.GetString("Scripts.Details.ObjectRecord"));
        Assert.Equal("… and 1,500 more (showing first 1,000)", string.Format(CultureInfo.InvariantCulture,
            strings.GetString("Scripts.Details.MoreRows"), 1500, 1000));
    }

    /// <summary>A missing document or catalog is a caller error.</summary>
    [Fact]
    public void MissingArgumentsAreRefused()
    {
        var document = new StructuredDocument(Domain(), DocumentText.Raw("door"));

        Assert.Throws<ArgumentNullException>(() => ScriptObjectRecordLayout.Create(null!, Strings()));
        Assert.Throws<ArgumentNullException>(() => ScriptObjectRecordLayout.Create(document, null!));
    }

    /// <summary>Creates a synthetic source binding with room for a handful of occurrences.</summary>
    /// <returns>A new domain; targets of another domain are foreign to it.</returns>
    private static InspectionDomain Domain()
    {
        return new InspectionDomain(new object(), 0, new object(), new object(), new object(), 4);
    }

    /// <summary>Builds an object document shaped like the presenter's: caption, both reference groups and properties.</summary>
    /// <param name="domain">The synthetic source binding.</param>
    /// <param name="caller">The occurrence that points at the object.</param>
    /// <param name="destination">The occurrence the object's resolved link opens.</param>
    /// <returns>A document with one incoming reference, one resolved and one unresolved link, and the checksum last.</returns>
    private static StructuredDocument FullDocument(InspectionDomain domain, InspectionTarget caller,
        InspectionTarget destination)
    {
        return new StructuredDocument(domain, DocumentText.Raw("door"), new InspectionTarget(domain, 0),
            DocumentText.Resource("Scripts.Details.ObjectCaption", "ZZZZ",
                DocumentText.Resource("Scripts.Details.Unregistered"), 0, "level1.gam"),
            links:
            [
                new DocumentReference(DocumentText.Raw("Next leads to landing"), destination),
                new DocumentReference(DocumentText.Raw("Next names nothing"))
            ],
            incoming: [new DocumentReference(DocumentText.Raw("guard points here through Next"), caller)],
            properties:
            [
                new DocumentProperty(DocumentText.Raw("ObjectTag"), DocumentText.Raw("door")),
                new DocumentProperty(DocumentText.Raw("Next"), DocumentText.Raw("landing")),
                new DocumentProperty(DocumentText.Resource("Fact.Checksum"), DocumentText.Raw("0x0000002A"))
            ]);
    }

    /// <summary>Loads the application's embedded English resources, so a missing key fails these checks.</summary>
    /// <returns>A real shared catalog over the distributed English strings.</returns>
    private static StringCatalog Strings()
    {
        using var stream = typeof(GamFile).Assembly.GetManifestResourceStream("AweMultitool.Resources.en-US.json")!;
        var strings = JsonSerializer.Deserialize<Dictionary<string, string>>(stream, FixtureJson)!;
        return new StringCatalog(new Dictionary<string, IReadOnlyDictionary<string, string>> { ["en-US"] = strings },
            CultureInfo.GetCultureInfo("en-US"));
    }
}
