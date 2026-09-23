using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using AweMultitool.Core.Formats.Gen4;
using AweMultitool.Core.Localization;
using AweMultitool.Core.Presentation.Maps;
using AweMultitool.Core.Presentation.Scenes;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Inspection;
using Slfx77.Multitool.Core.Localization;

namespace AweMultitool.Tests.Core.Presentation.Scenes;

/// <summary>Checks real grid measurements, optional authored markers, integrity and live localized summaries.</summary>
public sealed class Gen4DetailsPresentationTests
{
    private static readonly string[] GroupValues = ["1", "1", "1", "1"];

    /// <summary>Actual stored cells retain all group counts and inclusive bounds, regardless of object-marker visibility.</summary>
    [Fact]
    public void ParsedLevelPreservesObjectFactsCollisionGroupsAndInclusiveBounds()
    {
        var source = LevelFile.Parse(LevelBytes(), "level");
        source.WalkGrid[20 * LevelDocument.WalkGridSide + 10] = 1;
        source.WalkGrid[25 * LevelDocument.WalkGridSide + 12] = 2;
        source.WalkGrid[23 * LevelDocument.WalkGridSide + 11] = 3;
        source.WalkGrid[24 * LevelDocument.WalkGridSide + 10] = 4;
        source.WalkGrid[20 * LevelDocument.WalkGridSide + 12] = 255;
        var grid = Gen4WalkGridRenderer.Render(source, true, TestContext.Current.CancellationToken);
        var map = Map(source, grid);
        var document = Gen4DetailsPresentation.Create(source, grid, "Level {raw}", "Levelfile\\A level", map.Domain);
        var facts = Values(document.Facts);

        Assert.Equal("4", facts["Generation"]);
        Assert.Equal("1", facts["Objects"]);
        Assert.Equal("2", facts["Properties"]);
        Assert.Equal("byte-exact", facts["File"]);
        Assert.Equal("512 × 512", facts["Grid"]);
        Assert.Equal("5", facts["Marked"]);
        Assert.Equal("1", facts["3D object markers"]);
        Assert.Equal(GroupValues, Enumerable.Range(1, 4).Select(index => facts[$"Group {index}"]));
        Assert.Equal("1", facts["Unknown values"]);
        Assert.Equal("(10, 20)–(12, 25) · 3 × 6", facts["Marked bounds"]);
        Assert.Same(map.Domain, document.Domain);
        Assert.Null(document.Target);
        Assert.Empty(document.Sections);
    }

    /// <summary>The four existing explanatory note variants follow collision and marker state without asserting that markers must touch collision.</summary>
    /// <param name="marked">Whether any stored collision cell is nonzero.</param>
    /// <param name="markers">Whether authored object markers are included in this render.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ConditionalNotesAndFactsFollowCurrentRenderedMeasurements(bool marked, bool markers)
    {
        var source = LevelFile.Parse(LevelBytes(), "level");
        if (marked) source.WalkGrid[0] = 1;
        var grid = Gen4WalkGridRenderer.Render(source, markers, TestContext.Current.CancellationToken);
        var document = Gen4DetailsPresentation.Create(source, grid, "level", "Levelfile\\level", Map(source, grid).Domain);
        var facts = Values(document.Facts);
        var note = document.Note!.Resolve(Strings());

        Assert.Equal(marked, facts.ContainsKey("Marked bounds"));
        Assert.Equal(markers, facts.ContainsKey("3D object markers"));
        Assert.DoesNotContain("Unknown values", facts.Keys);
        Assert.Contains(marked ? "stored row-major orientation" : "every collision cell is zero", note, StringComparison.Ordinal);
        Assert.Equal(marked, note.Contains("colors and marker styling", StringComparison.Ordinal));
        Assert.DoesNotContain("colours", note, StringComparison.Ordinal);
        Assert.Equal(markers && marked, note.Contains("marker need not touch collision", StringComparison.Ordinal));
        Assert.Equal(markers && !marked, note.Contains("White markers are authored initial object positions", StringComparison.Ordinal));
    }

    /// <summary>Malformed trailing data reports exactly how much the real parser consumed; translated labels and numeric formats leave source labels untouched.</summary>
    [Fact]
    public void PartialConsumptionAndLiveLocalizationPreserveRawNamesAndMapDomain()
    {
        var bytes = LevelBytes();
        Array.Resize(ref bytes, bytes.Length + 1);
        var source = LevelFile.Parse(bytes, "Level {raw}");
        Assert.False(source.IsComplete);
        var cells = new byte[LevelDocument.WalkGridBytes];
        Array.Fill(cells, (byte)1, 0, 1234);
        var grid = Gen4WalkGridRenderer.Render(cells, TestContext.Current.CancellationToken);
        var domain = new InspectionDomain(new object(), 8, source, new object(), new object(), 0);
        var document = Gen4DetailsPresentation.Create(source, grid, source.Name, "Levelfile\\{raw}", domain);
        var facts = Values(document.Facts);

        Assert.Equal($"{source.BytesConsumed.ToString("N0", CultureInfo.GetCultureInfo("en-US"))} of {source.Length.ToString("N0", CultureInfo.GetCultureInfo("en-US"))} bytes", facts["File"]);
        Assert.Equal("1,234", facts["Marked"]);
        var marked = Assert.Single(document.Facts, property => property.Name.Resolve(Strings()) == "Marked");
        var french = AppStrings.Create(CultureInfo.GetCultureInfo("fr-FR"));
        Assert.Equal(1234.ToString("N0", french.Culture), marked.Value.Resolve(french));
        Assert.NotEqual(marked.Name.Resolve(Strings()), marked.Name.Resolve(Strings(true)));
        Assert.NotEqual(document.Note!.Resolve(Strings()), document.Note.Resolve(Strings(true)));
        Assert.Equal("Level {raw}", document.Title.Resolve(Strings(true)));
        Assert.Equal("Levelfile\\{raw}", document.Caption!.Resolve(Strings(true)));
        Assert.Same(domain, document.Domain);
        Assert.Null(document.Target);
    }

    /// <summary>Serializes the existing C3DOBJECT layout with two real properties, a zero-animation tail and a complete fixed grid.</summary>
    private static byte[] LevelBytes()
    {
        const int header = 40;
        const int prefix = 174;
        const int property = 129;
        const int tail = 756;
        var gridStart = header + prefix + 2 * property + tail + 1;
        var bytes = new byte[gridStart + LevelDocument.WalkGridBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, LevelDocument.FormatVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(36), 1);
        "IA3D"u8.CopyTo(bytes.AsSpan(header));
        Encoding.ASCII.GetBytes("CGAMEOBJECT_C3DOBJECT", bytes.AsSpan(header + 4));
        Encoding.ASCII.GetBytes("Object {raw}", bytes.AsSpan(header + 132));
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(header + 172), 2);
        Encoding.ASCII.GetBytes("POSITION", bytes.AsSpan(header + prefix));
        Encoding.ASCII.GetBytes("0,0,100", bytes.AsSpan(header + prefix + 32));
        Encoding.ASCII.GetBytes("AUTHORED", bytes.AsSpan(header + prefix + property));
        Encoding.ASCII.GetBytes("unchanged", bytes.AsSpan(header + prefix + property + 32));
        bytes[gridStart - 1] = 1;
        return bytes;
    }

    /// <summary>Gets the exact existing cell/object domain from the production map adapter.</summary>
    private static Gen4MapPresentation Map(LevelDocument source, Gen4WalkGridRender grid)
        => new(source, grid, new object(), 4, source, "level");

    /// <summary>Resolves current facts with the real English catalog.</summary>
    private static Dictionary<string, string> Values(IEnumerable<DocumentProperty> properties)
    {
        var catalog = Strings();
        return properties.ToDictionary(property => property.Name.Resolve(catalog), property => property.Value.Resolve(catalog));
    }

    /// <summary>Creates fresh catalog views without rebuilding the retained source or presentation.</summary>
    private static IStringCatalog Strings(bool pseudo = false) => AppStrings.Create(CultureInfo.GetCultureInfo("en-US"), pseudo);
}
