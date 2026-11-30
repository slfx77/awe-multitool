using System.Globalization;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Localization;
using AweMultitool.Core.Presentation.Textures;
using AweMultitool.Tests.Core.Formats.Canvas;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Localization;

namespace AweMultitool.Tests.Core.Presentation.Textures;

/// <summary>Checks preserved texture details, omission rules and source identity through real headers and explicit metadata.</summary>
public sealed class TextureDetailsPresentationTests
{
    private static readonly string[] MinimalFactKeys = ["Source", "File", "Dimensions", "Decoded bytes"];

    /// <summary>A decoded existing OmCv fixture retains its header facts and exact source occurrence without inventing a palette.</summary>
    [Fact]
    public void ParsedOmtFactsMatchTheDecodedPreview()
    {
        using var fixture = new OmtThumbnailFixture();
        Assert.True(OmCvDecoder.TryReadInfo(fixture.Payload, out var info));
        var reference = fixture.Reference with { Info = info };
        var image = fixture.Source.Decode(reference, TestContext.Current.CancellationToken);
        var document = TextureDetailsPresentation.Create(reference, image, fixture.Source, 4);
        var facts = Values(document.Facts);

        Assert.Equal("sprite|face", document.Title.Resolve(Strings()));
        Assert.Equal("live chunk", facts["Source"]);
        Assert.Equal("source.omt", facts["Container"]);
        Assert.Equal("42", facts["Chunk id"]);
        Assert.Equal("3 × 2", facts["Dimensions"]);
        Assert.Equal("32-bit", facts["Depth"]);
        Assert.Equal("keyed", facts["Transparency"]);
        Assert.Equal("1 byte(s)", facts["Pack unit"]);
        Assert.Equal("12", facts["Row bytes"]);
        Assert.Equal("64", facts["Stored bytes"]);
        Assert.Equal("24", facts["Decoded bytes"]);
        Assert.DoesNotContain("Palette", facts.Keys);
        Assert.Null(document.Note);
        Assert.Empty(document.Sections);
        Assert.Same(reference, document.Domain.CatalogIdentity);
    }

    /// <summary>A missing header and nonpositive stored size do not manufacture unsupported fields from decoded depth or zeros.</summary>
    /// <param name="storedLength">An absent or unavailable stored size.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void MissingHeaderAndStoredSizeRemainOmitted(int storedLength)
    {
        var reference = Reference() with { Length = storedLength, ChunkId = -1 };
        var document = TextureDetailsPresentation.Create(reference, new CanvasImage(4, 2, 32, new byte[32]), new object(), 0);
        var facts = Values(document.Facts);

        Assert.Equal(MinimalFactKeys, facts.Keys);
        Assert.Equal("4 × 2", facts["Dimensions"]);
        Assert.Equal("32", facts["Decoded bytes"]);
        Assert.Null(document.Note);
    }

    /// <summary>Loose metadata retains declared depth/transparency while OMT packing fields remain absent and dimensions come from decoded pixels.</summary>
    /// <param name="transparency">The declared storage mechanism, independent of measured alpha.</param>
    /// <param name="expected">The original display wording.</param>
    [Theory]
    [InlineData(TransparencyKind.None, "none")]
    [InlineData(TransparencyKind.ColorKey, "keyed")]
    [InlineData(TransparencyKind.AlphaChannel, "alpha channel")]
    public void LooseFormatFactsDoNotInventContainerStorage(TransparencyKind transparency, string expected)
    {
        var reference = Reference() with { Info = new CanvasInfo(999, 888, 8, transparency), Length = 1024 };
        var image = new CanvasImage(4, 2, 32, new byte[32]);
        var facts = Values(TextureDetailsPresentation.Create(reference, image, new object(), 0).Facts);

        Assert.Equal(Path.GetFileName(reference.SourcePath), facts["File"]);
        Assert.Equal("loose file", facts["Source"]);
        Assert.Equal("4 × 2", facts["Dimensions"]);
        Assert.Equal("8-bit", facts["Depth"]);
        Assert.Equal(expected, facts["Transparency"]);
        Assert.Equal("1,024", facts["Stored bytes"]);
        Assert.DoesNotContain("Pack unit", facts.Keys);
        Assert.DoesNotContain("Row bytes", facts.Keys);
        Assert.DoesNotContain("Palette", facts.Keys);
        Assert.DoesNotContain("Container", facts.Keys);
    }

    /// <summary>Mip metadata names the displayed authored level while dimensions and byte count follow its actual pixels.</summary>
    [Fact]
    public void SelectedMipDetailsUseDisplayedDimensions()
    {
        var reference = Reference() with { Info = new CanvasInfo(4, 4, 16, TransparencyKind.None) };
        var document = TextureDetailsPresentation.Create(reference, new CanvasImage(2, 2, 16, new byte[16]),
            new object(), 2, mipLevel: 1);
        var facts = Values(document.Facts);

        Assert.Equal("2 × 2", facts["Dimensions"]);
        Assert.Equal("1", facts["Mip level"]);
        Assert.Equal("16", facts["Decoded bytes"]);
        Assert.Null(document.Note);
    }

    /// <summary>Rejected lower-level metadata remains a contextual diagnostic alongside a successfully decoded top image.</summary>
    [Fact]
    public void MipFailureIsReportedWithoutInventingLevels()
    {
        var document = TextureDetailsPresentation.Create(Reference(), new CanvasImage(4, 4, 16, new byte[64]),
            new object(), 2, mipDiagnostic: "Stored rows are ambiguous.");

        Assert.DoesNotContain("Mip level", Values(document.Facts).Keys);
        Assert.Equal("Authored mip selection is unavailable: Stored rows are ambiguous.", document.Note?.Resolve(Strings()));
    }

    /// <summary>Palette identifiers remain authored strings; only exact none suppresses the row, even when a count is present.</summary>
    /// <param name="kind">The authored OMT palette identifier.</param>
    /// <param name="shown">Whether the existing detail rule presents this identifier.</param>
    [Theory]
    [InlineData("OPa2", true)]
    [InlineData("OmPa", true)]
    [InlineData("none", false)]
    public void PalettePresenceFollowsTheAuthoredKind(string kind, bool shown)
    {
        var reference = Reference() with
        {
            Origin = CanvasOrigin.LiveChunk,
            Info = new CanvasInfo(1, 1, 8, TransparencyKind.None, new OmtCanvasInfo(0, 2, 0, kind, 256))
        };
        var document = TextureDetailsPresentation.Create(reference, new CanvasImage(1, 1, 8, new byte[4]), new object(), 2);
        var facts = Values(document.Facts);

        Assert.Equal("0 byte(s)", facts["Pack unit"]);
        Assert.Equal("0", facts["Row bytes"]);
        Assert.Equal(shown, facts.ContainsKey("Palette"));
        if (shown) Assert.Equal(kind + ", 256 entries", facts["Palette"]);
    }

    /// <summary>Live language and numeric-culture changes preserve the same document, raw names, palette identity and decoded pixels.</summary>
    [Fact]
    public void ExistingDocumentLocalizesWithoutChangingSourceData()
    {
        const string paletteKind = "OPa2 {authored}";
        var reference = Reference() with
        {
            Origin = CanvasOrigin.Recovered,
            Length = 12_345,
            Info = new CanvasInfo(64, 16, 8, TransparencyKind.ColorKey, new OmtCanvasInfo(1024, 2, 4, paletteKind, 256))
        };
        var pixels = new byte[4096];
        pixels[0] = 137;
        var image = new CanvasImage(64, 16, 8, pixels);
        var document = TextureDetailsPresentation.Create(reference, image, new object(), 3);
        var english = Strings();
        var pseudo = Strings(pseudo: true);
        var french = AppStrings.Create(CultureInfo.GetCultureInfo("fr-FR"));

        Assert.Equal(reference.Name, document.Title.Resolve(pseudo));
        Assert.Equal(Path.GetFileName(reference.SourcePath), document.Facts[1].Value.Resolve(pseudo));
        Assert.NotEqual(document.Facts[0].Name.Resolve(english), document.Facts[0].Name.Resolve(pseudo));
        Assert.NotEqual(document.Facts[0].Value.Resolve(english), document.Facts[0].Value.Resolve(pseudo));
        var palette = document.Facts.Single(property => property.Name.Resolve(english) == "Palette").Value;
        Assert.Equal(paletteKind + ", 256 entries", palette.Resolve(english));
        Assert.Contains(paletteKind, palette.Resolve(pseudo), StringComparison.Ordinal);
        var stored = document.Facts.Single(property => property.Name.Resolve(english) == "Stored bytes").Value;
        Assert.Equal(12_345.ToString("N0", french.Culture), stored.Resolve(french));
        Assert.NotEqual(stored.Resolve(english), stored.Resolve(french));
        Assert.Contains("not in the container's directory", document.Note!.Resolve(english), StringComparison.Ordinal);
        Assert.NotEqual(document.Note.Resolve(english), document.Note.Resolve(pseudo));
        Assert.Equal(137, pixels[0]);
        Assert.Equal(paletteKind, reference.Info!.Omt!.PaletteKind);
        Assert.Same(reference, document.Domain.CatalogIdentity);
    }

    /// <summary>Duplicate record values, source replacement and separate sources never reuse another occurrence's inspection target.</summary>
    [Fact]
    public void ExactOccurrenceSourceAndGenerationAreRetained()
    {
        var reference = Reference() with { ChunkId = 7, Offset = 42 };
        var duplicate = reference with { };
        var image = new CanvasImage(1, 1, 32, new byte[4]);
        var source = new object();
        var first = TextureDetailsPresentation.Create(reference, image, source, 5);
        var second = TextureDetailsPresentation.Create(duplicate, image, source, 5);
        var replacement = TextureDetailsPresentation.Create(reference, image, source, 6);
        var otherSource = TextureDetailsPresentation.Create(reference, image, new object(), 5);

        Assert.Equal(reference, duplicate);
        Assert.NotSame(reference, duplicate);
        Assert.Same(reference, first.Domain.CatalogIdentity);
        Assert.Same(duplicate, second.Domain.CatalogIdentity);
        Assert.Same(source, first.Domain.SourceIdentity);
        Assert.Equal(5, first.Domain.SourceGeneration);
        Assert.Equal(6, replacement.Domain.SourceGeneration);
        Assert.NotEqual(first.Target, second.Target);
        Assert.NotEqual(first.Target, replacement.Target);
        Assert.NotEqual(first.Target, otherSource.Target);
        Assert.Same(first.Domain, first.Target!.Domain);
        Assert.Equal(0, first.Target.OccurrenceIndex);
    }

    /// <summary>A later displayed frame has one-based, live-localizable metadata without changing the source identity.</summary>
    [Fact]
    public void SelectedFrameFactsRetainOccurrenceAndLocalize()
    {
        var reference = Reference();
        var source = new object();
        var pixels = new byte[] { 0, 0, 255, 255 };
        var document = TextureDetailsPresentation.Create(reference, new CanvasImage(1, 1, 32, pixels), source, 6,
            frameIndex: 1, frameCount: 3);
        var facts = Values(document.Facts);
        Assert.Equal("2 of 3", facts["Frame"]);
        Assert.DoesNotContain("Mip level", facts.Keys);
        var frame = document.Facts.Single(property => property.Name.Resolve(Strings()) == "Frame");
        Assert.NotEqual(frame.Value.Resolve(Strings()), frame.Value.Resolve(Strings(pseudo: true)));
        Assert.Same(source, document.Domain.SourceIdentity);
        Assert.Same(reference, document.Domain.CatalogIdentity);
        Assert.Equal(6, document.Domain.SourceGeneration);
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, pixels);
    }

    /// <summary>A selected frame in a bounded prefix does not misrepresent that prefix as the total count.</summary>
    [Fact]
    public void PartialDiscoveryOmitsUnknownTotal()
    {
        var document = TextureDetailsPresentation.Create(Reference(), new CanvasImage(1, 1, 32, new byte[4]),
            new object(), 1, frameIndex: 1, frameDiagnostic: "Frame limit reached");
        Assert.Equal("2", Values(document.Facts)["Frame"]);
        Assert.Contains("Frame limit reached", document.Note!.Resolve(Strings()), StringComparison.Ordinal);
    }

    /// <summary>A rejected census is visible beside a usable first frame without inventing a known frame count.</summary>
    [Fact]
    public void FrameDiscoveryFailureKeepsRawDiagnosticAndOmitsFrameFact()
    {
        const string diagnostic = "Frame limit {256}: malformed tail";
        var document = TextureDetailsPresentation.Create(Reference(), new CanvasImage(1, 1, 32, new byte[4]),
            new object(), 1, frameDiagnostic: diagnostic);
        Assert.DoesNotContain("Frame", Values(document.Facts).Keys);
        Assert.Equal("Additional image frames are unavailable: " + diagnostic, document.Note!.Resolve(Strings()));
        Assert.Contains(diagnostic, document.Note.Resolve(Strings(pseudo: true)), StringComparison.Ordinal);
    }

    /// <summary>Creates a source-independent occurrence with raw braces that must never be interpreted as resource placeholders.</summary>
    private static CanvasRef Reference() => new()
    {
        Origin = CanvasOrigin.LooseFile,
        SourcePath = Path.Combine("absent", "image {1}.png"),
        Name = "image {0}",
        Length = 80
    };

    /// <summary>Uses actual embedded labels and formatting resources when checking preserved fact values.</summary>
    private static Dictionary<string, string> Values(IEnumerable<DocumentProperty> rows)
    {
        var strings = Strings();
        return rows.ToDictionary(property => property.Name.Resolve(strings), property => property.Value.Resolve(strings));
    }

    /// <summary>Supplies the real English catalog and its pseudo-localized expansion.</summary>
    private static IStringCatalog Strings(bool pseudo = false) => AppStrings.Create(CultureInfo.GetCultureInfo("en-US"), pseudo);
}
