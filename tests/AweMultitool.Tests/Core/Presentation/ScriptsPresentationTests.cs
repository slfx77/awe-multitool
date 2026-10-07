using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Script;
using AweMultitool.Core.Presentation.Scripts;
using Slfx77.Multitool.Core.Localization;

namespace AweMultitool.Tests.Core.Presentation;

/// <summary>Checks original script detail content and exact reference identities through the portable shared adapter.</summary>
public sealed class ScriptsPresentationTests : IDisposable
{
    private static readonly JsonSerializerOptions FixtureJson = new() { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };
    private static readonly string[] ExpectedDoorLinks =
    [
        "LevelName → level2.gam", "StartPoint → landing · level2 (+1 other level(s))",
        "Next → missing — no entity holds this tag", "AIPatrol → turn — engine keyword (suspected)",
        "FaceObject → c3dgoddard — C3DGoddard, spawned by the engine"
    ];
    private static readonly string[] ExpectedFieldLabels = ["Field 0", "Field 1", "Field 2"];
    private readonly string _root = Path.Combine(Path.GetTempPath(), "AweMultitool.ScriptDetails." + Guid.NewGuid().ToString("N"));

    /// <summary>Creates an isolated directory for small authored GAM sources read by the real catalog.</summary>
    public ScriptsPresentationTests() => Directory.CreateDirectory(_root);

    /// <summary>Preserves door/self links, ambiguity, all unresolved classes, duplicate tags and incoming navigation.</summary>
    [Fact]
    public void OriginalWiringAndOccurrenceIdentitySurvivePresentation()
    {
        WriteLevel("level1", 1,
            [("ObjectTag", "door"), ("LevelName", "level2.gam"), ("StartPoint", "landing"),
                ("Next", "missing"), ("AIPatrol", "turn"), ("FaceObject", "c3dgoddard")],
            [("ObjectTag", "same"), ("LevelName", "level1.gam"), ("Next", "same")],
            [("ObjectTag", "same")]);
        WriteLevel("level2", 0, [("ObjectTag", "landing")]);
        WriteLevel("level3", 0, [("ObjectTag", "landing")]);
        var catalog = GamScriptCatalog.Load(_root, TestContext.Current.CancellationToken);
        Assert.Empty(catalog.Failures);
        var level1 = catalog.FindLevel("level1")!;
        var level2 = catalog.FindLevel("level2")!;
        var sourceIdentity = new object();
        var presentation = new ScriptsPresentation(catalog, [], sourceIdentity, 4);
        var strings = Strings();

        var door = presentation.Object(level1, 0);
        Assert.Equal("door", door.Title.Resolve(strings));
        Assert.Equal("ZZZZ · unregistered · object #0 · level1.gam", door.Caption!.Resolve(strings));
        Assert.Equal(ExpectedDoorLinks, door.Links.Select(link => link.Label.Resolve(strings)));
        Assert.All(door.Links.Skip(2), link => Assert.Null(link.Target));
        Assert.True(presentation.TryResolveLevel(door.Links[0].Target!, out var destination, out var index));
        Assert.Same(level2, destination);
        Assert.Equal(-1, index);
        Assert.True(presentation.TryResolveLevel(door.Links[1].Target!, out destination, out index));
        Assert.Same(level2, destination);
        Assert.Equal(0, index);
        Assert.Equal("0x00000001 — does not verify", door.Properties[^1].Value.Resolve(strings));
        Assert.Equal(level1.Level.Objects[0].Properties.Select(property => property.Display()),
            door.Properties.SkipLast(1).Select(property => property.Value.Resolve(strings)));

        var self = presentation.Object(level1, 1);
        Assert.Equal("LevelName → level1.gam (this level)", self.Links[0].Label.Resolve(strings));
        Assert.Null(self.Links[0].Target);
        Assert.Equal(self.Target, self.Links[1].Target);
        Assert.NotEqual(self.Target, presentation.Object(level1, 2).Target);
        var incoming = Assert.Single(presentation.Object(level2, 0).Incoming);
        Assert.Equal("door · StartPoint · level1", incoming.Label.Resolve(strings));
        Assert.Equal(door.Target, incoming.Target);
        Assert.False(new ScriptsPresentation(catalog, [], sourceIdentity, 5)
            .TryResolveLevel(door.Target!, out _, out _));
        Assert.Equal("3", presentation.Level(level1).Facts[0].Value.Resolve(strings));
        Assert.Equal("5", presentation.Level(level1).Facts[1].Value.Resolve(strings));
    }

    /// <summary>Equal table names and authored indices remain distinct while text and every line field stay exact.</summary>
    [Fact]
    public void TablesKeepRawTextFieldsAndLanguageIndependentIdentity()
    {
        var catalog = GamScriptCatalog.Load(_root, TestContext.Current.CancellationToken);
        var line = Line("say\tcafé\t", 17, "say", "café", "");
        var table = Table("same.sbt", ScriptTableKind.Dialogue, line, Line("", 0, ""));
        var other = Table("same.sbt", ScriptTableKind.Script, Line(line.Text, line.ByteCount, "say", "café", ""));
        var presentation = new ScriptsPresentation(catalog,
        [
            new(Path.Combine(_root, "one", "same.sbt"), "same", table),
            new(Path.Combine(_root, "two", "same.sbt"), "same", other)
        ], new object(), 1);
        var strings = Strings();
        var pseudo = Strings(pseudo: true);
        var document = presentation.Table(table);
        var details = presentation.Line(table, line);

        Assert.Equal("dialogue table", document.Caption!.Resolve(strings));
        Assert.Equal("say\tcafé\t\n", document.Text!.Resolve(strings));
        Assert.Equal(document.Text.Resolve(strings), document.Text.Resolve(pseudo));
        Assert.Equal(line.Text, details.Facts[0].Value.Resolve(pseudo));
        Assert.Equal("17", details.Facts[1].Value.Resolve(strings));
        Assert.Equal(ExpectedFieldLabels, details.Properties.Select(property => property.Name.Resolve(strings)));
        Assert.Equal(line.Fields, details.Properties.Select(property => property.Value.Resolve(pseudo)));
        Assert.NotEqual(details.Title.Resolve(strings), details.Title.Resolve(pseudo));
        Assert.NotEqual(document.Target, presentation.Table(other).Target);
        Assert.NotEqual(details.Target, presentation.Line(other, other.Lines[0]).Target);
        Assert.Equal(details.Target, presentation.Line(table, line).Target);
        Assert.Throws<ArgumentException>(() => presentation.Line(other, line));
        Assert.Empty(presentation.Line(table, table.Lines[1]).Properties);
    }

    /// <summary>Empty tables retain their original note and no fabricated text or properties.</summary>
    [Fact]
    public void EmptyTablePreservesItsSummary()
    {
        var catalog = GamScriptCatalog.Load(_root, TestContext.Current.CancellationToken);
        var table = Table("empty.sbt", ScriptTableKind.Script);
        var presentation = new ScriptsPresentation(catalog, [new("empty.sbt", "empty", table)], new object(), 0);
        var document = presentation.Table(table);
        Assert.Null(document.Text);
        Assert.Empty(document.Properties);
        Assert.Equal("One of the five shipped tables that declare no lines at all.", document.Note!.Resolve(Strings()));
        Assert.Equal("0", document.Facts[1].Value.Resolve(Strings()));
    }

    /// <summary>Loads actual embedded application keys so missing migrated labels fail these content checks.</summary>
    /// <param name="pseudo">Whether shared pseudo-localization expands resources while preserving raw source text.</param>
    /// <returns>A real shared catalog over the application's distributed English resources.</returns>
    private static StringCatalog Strings(bool pseudo = false)
    {
        using var stream = typeof(GamFile).Assembly.GetManifestResourceStream("AweMultitool.Resources.en-US.json")!;
        var strings = JsonSerializer.Deserialize<Dictionary<string, string>>(stream, FixtureJson)!;
        return new StringCatalog(new Dictionary<string, IReadOnlyDictionary<string, string>> { ["en-US"] = strings },
            CultureInfo.GetCultureInfo("en-US"), pseudo);
    }

    /// <summary>Creates a parsed table with original line objects without introducing a second parser.</summary>
    /// <param name="name">Authored source label.</param><param name="kind">The existing table classification.</param>
    /// <param name="lines">Original line occurrences, including duplicates.</param>
    /// <returns>A small synthetic parsed table.</returns>
    private static ScriptTable Table(string name, ScriptTableKind kind, params ScriptLine[] lines) =>
        new() { Name = name, Kind = kind, Lines = lines, BytesConsumed = 0 };

    /// <summary>Creates a line whose repeated authored index cannot substitute for file and occurrence identity.</summary>
    /// <param name="text">Exact decoded text.</param><param name="bytes">Declared byte length.</param>
    /// <param name="fields">Exact tab-separated fields.</param><returns>An original line occurrence.</returns>
    private static ScriptLine Line(string text, int bytes, params string[] fields) =>
        new() { Index = 0, Text = text, ByteCount = bytes, Fields = fields, EndsWithNewLine = true };

    /// <summary>Writes small real big-endian GAM objects using only original text properties.</summary>
    /// <param name="name">The source stem used by cross-level resolution.</param>
    /// <param name="checksum">Explicit checksum, allowing invalid-checksum evidence.</param>
    /// <param name="objects">Ordered authored property pairs for each object.</param>
    private void WriteLevel(string name, uint checksum, params (string Name, string Value)[][] objects)
    {
        using var stream = File.Create(Path.Combine(_root, name + ".gam"));
        stream.Write("LEV1"u8);
        WriteWord(stream, (uint)objects.Length);
        foreach (var properties in objects)
        {
            stream.Write("ZZZZ"u8);
            WriteWord(stream, (uint)properties.Length);
            foreach (var (property, value) in properties)
            {
                var nameBytes = Encoding.Latin1.GetBytes(property);
                var valueBytes = Encoding.Latin1.GetBytes(value);
                stream.WriteByte((byte)nameBytes.Length);
                stream.Write(nameBytes);
                WriteWord(stream, (uint)GamValueKind.Text);
                WriteWord(stream, (uint)valueBytes.Length);
                stream.WriteByte((byte)valueBytes.Length);
                stream.Write(valueBytes);
            }
            WriteWord(stream, checksum);
        }
    }

    /// <summary>Writes one original big-endian header field without changing fixture ownership.</summary>
    /// <param name="stream">The owned fixture stream.</param><param name="value">The unsigned field.</param>
    private static void WriteWord(Stream stream, uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        stream.Write(bytes);
    }

    /// <summary>Removes only this test instance's generated temporary source directory.</summary>
    public void Dispose() => Directory.Delete(_root, recursive: true);
}
