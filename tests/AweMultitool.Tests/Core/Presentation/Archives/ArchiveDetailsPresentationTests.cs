using System.Globalization;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Core.Localization;
using AweMultitool.Core.Presentation.Archives;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Localization;

namespace AweMultitool.Tests.Core.Presentation.Archives;

/// <summary>Checks exact cabinet metadata, live display and occurrence identity without opening archive payloads.</summary>
public sealed class ArchiveDetailsPresentationTests
{
    private static readonly string[] FactNames = ["Identity", "Volume", "Offset", "Decoded bytes", "Stored bytes", "Export path"];

    /// <summary>Loose files retain exact relative identity and byte counts without inventing archive storage fields.</summary>
    [Fact]
    public void LooseFileFactsExcludeContainerMetadataAndRetainLocalizedDisplay()
    {
        var entry = new ArchiveCatalogEntry(2, new AssetReference("folder-source", "audio/voice {0}.wav"),
            new ArchiveEntry { Directory = "audio", Name = "voice {0}.wav", Size = 12_345 },
            "audio/voice {0}.wav", false, isLooseFile: true);
        var source = new object();
        var document = ArchiveDetailsPresentation.Create(entry, source, 5);
        foreach (var strings in new[] { Strings(), Strings(pseudo: true), AppStrings.Create(CultureInfo.GetCultureInfo("fr-FR")) })
        {
            var facts = Values(document, strings);
            Assert.Equal(3, facts.Count);
            Assert.Equal(entry.OriginalPath, document.Title.Resolve(strings));
            Assert.Equal(entry.Reference.Path, facts[strings.GetString("Archive.Details.Identity")]);
            Assert.Equal(strings.Format("Archive.Details.Count", 12_345L), facts[strings.GetString("Fact.Bytes")]);
            Assert.Equal(entry.ExportPath, facts[strings.GetString("Archive.Details.ExportPath")]);
            Assert.DoesNotContain(strings.GetString("Archive.Details.Volume"), facts.Keys);
            Assert.DoesNotContain(strings.GetString("Archive.Details.Offset"), facts.Keys);
            Assert.DoesNotContain(strings.GetString("Fact.Storedbytes"), facts.Keys);
            Assert.DoesNotContain(strings.GetString("Fact.Decodedbytes"), facts.Keys);
        }
        Assert.Same(source, document.Domain.SourceIdentity);
        Assert.Same(entry, document.Domain.CatalogIdentity);
        Assert.Equal(5, document.Domain.SourceGeneration);
        Assert.Null(document.Note);
    }

    /// <summary>Disc locations retain their logical unit through localization without claiming cabinet volumes or byte offsets.</summary>
    [Fact]
    public void DiscFactsIdentifyLogicalSectorWithoutCabinetFields()
    {
        var entry = new ArchiveCatalogEntry(1, new AssetReference("disc-source", "records/00000001"),
            new ArchiveEntry { Directory = "DATA", Name = "voice.wav", Offset = 27, Size = 4097 },
            "DATA/voice.wav", false, discSector: 27);
        var document = ArchiveDetailsPresentation.Create(entry, new object(), 2);
        foreach (var strings in new[] { Strings(), Strings(pseudo: true) })
        {
            var facts = Values(document, strings);
            Assert.Equal(strings.Format("Archive.Details.Number", 27), facts[strings.GetString("Archive.Details.Sector")]);
            Assert.DoesNotContain(strings.GetString("Archive.Details.Volume"), facts.Keys);
            Assert.DoesNotContain(strings.GetString("Archive.Details.Offset"), facts.Keys);
            Assert.Equal(entry.Reference.Path, facts[strings.GetString("Archive.Details.Identity")]);
            Assert.Equal(entry.ExportPath, facts[strings.GetString("Archive.Details.ExportPath")]);
            Assert.Equal(5, facts.Count);
        }
    }

    /// <summary>OMT details retain signed identity and empty authored names without displaying cabinet volume metadata.</summary>
    [Fact]
    public void OmtFactsPreserveRawIdentityAndDeclaredMediaKind()
    {
        var original = new OmtSourceDirectoryEntry(7, 2, 3, "Canv", -42, "", 8, 12, 24, 20);
        var entry = new ArchiveCatalogEntry(7, new AssetReference("omt-source", "records/00000007"),
            new ArchiveEntry { Name = "Canv_-42", Directory = "Canv", Offset = 8, Size = 12 },
            "Canv/Canv_-42", false, original);
        var strings = Strings();
        var document = ArchiveDetailsPresentation.Create(entry, new object(), 4);
        var facts = Values(document, strings);

        Assert.Equal("Canv/", document.Title.Resolve(strings));
        Assert.DoesNotContain(strings.GetString("Archive.Details.Volume"), facts.Keys);
        Assert.Equal("", facts[strings.GetString("Archive.Details.RawName")]);
        Assert.Equal("-42", facts[strings.GetString("Archive.Details.ChunkId")]);
        Assert.Equal("2", facts[strings.GetString("Archive.Details.TypeOrdinal")]);
        Assert.Equal("3", facts[strings.GetString("Archive.Details.EntryOrdinal")]);
        Assert.Equal("Canv/Canv_-42", facts[strings.GetString("Archive.Details.ExportPath")]);
        Assert.Equal("Image", ArchiveAssetTypeHints.GetKindId(entry));
        Assert.Equal("Image", Assert.Single(ArchiveAssetTypeHints.CreateOptions([entry])).Id);
    }

    /// <summary>All previous details survive, including uncompressed stored-size rules and metadata outside read admission.</summary>
    /// <param name="compressed">Whether the original descriptor has compressed storage.</param>
    /// <param name="decoded">The authored decoded size, including an unreadable negative value.</param>
    /// <param name="stored">The authored compressed size.</param>
    /// <param name="expectedStored">The original details contract's reported stored size.</param>
    [Theory]
    [InlineData(true, 12_345L, 2_345L, 2_345L)]
    [InlineData(false, 12_345L, 9_999L, 12_345L)]
    [InlineData(true, -1L, 0L, 0L)]
    public void OriginalFactsPreserveAuthoredPathsAndStorageMetadata(bool compressed, long decoded, long stored,
        long expectedStored)
    {
        var entry = Entry(compressed, decoded, stored);
        var document = ArchiveDetailsPresentation.Create(entry, new object(), 3);
        var strings = Strings();
        var facts = Values(document, strings);

        Assert.Equal(entry.OriginalPath, document.Title.Resolve(strings));
        Assert.Equal(FactNames, document.Facts.Select(property => property.Name.Resolve(strings)));
        Assert.Equal("records/identity {2}", facts["Identity"]);
        Assert.Equal("3", facts["Volume"]);
        Assert.Equal("4294967301", facts["Offset"]);
        Assert.Equal(decoded.ToString("N0", strings.Culture), facts["Decoded bytes"]);
        Assert.Equal(expectedStored.ToString("N0", strings.Culture), facts["Stored bytes"]);
        Assert.Equal("safe/voice {3} [record-7].wav", facts["Export path"]);
        Assert.Null(document.Note);
        Assert.Empty(document.Properties);
        Assert.Empty(document.Sections);
        if (decoded < 0) Assert.False(entry.CanRead);
    }

    /// <summary>Collision notes and labels localize in place while braces and original path separators remain source text.</summary>
    [Fact]
    public void ExistingDocumentLocalizesWithoutReformattingMachinePaths()
    {
        var entry = Entry(conflictingPath: true);
        var document = ArchiveDetailsPresentation.Create(entry, new object(), 7);
        var english = Strings();
        var pseudo = Strings(pseudo: true);
        var french = AppStrings.Create(CultureInfo.GetCultureInfo("fr-FR"));

        Assert.Equal("..\\Authored {0}/voice {1}.wav", document.Title.Resolve(english));
        Assert.Equal(document.Title.Resolve(english), document.Title.Resolve(pseudo));
        Assert.Equal(entry.Reference.Path, document.Facts[0].Value.Resolve(pseudo));
        Assert.Equal(entry.ExportPath, document.Facts[^1].Value.Resolve(pseudo));
        Assert.NotEqual(document.Facts[0].Name.Resolve(english), document.Facts[0].Name.Resolve(pseudo));
        Assert.Equal(english.GetString("Archive.Collision"), document.Note!.Resolve(english));
        Assert.NotEqual(document.Note.Resolve(english), document.Note.Resolve(pseudo));
        Assert.Equal(12_345L.ToString("N0", french.Culture), document.Facts[3].Value.Resolve(french));
        Assert.NotEqual(document.Facts[3].Value.Resolve(english), document.Facts[3].Value.Resolve(french));
        Assert.Equal("..\\Authored {0}/voice {1}.wav", entry.OriginalPath);
        Assert.Equal("safe/voice {3} [record-7].wav", entry.ExportPath);
        Assert.True(entry.HasConflictingPath);
    }

    /// <summary>Duplicate authored names and equal metadata never merge distinct cabinet occurrences or source generations.</summary>
    [Fact]
    public void ExactOccurrenceSourceAndGenerationRemainIndependent()
    {
        var source = new object();
        var entry = Entry();
        var duplicate = Entry();
        var first = ArchiveDetailsPresentation.Create(entry, source, 5);
        var second = ArchiveDetailsPresentation.Create(duplicate, source, 5);
        var replacement = ArchiveDetailsPresentation.Create(entry, source, 6);
        var otherSource = ArchiveDetailsPresentation.Create(entry, new object(), 5);

        Assert.Equal(entry.OriginalPath, duplicate.OriginalPath);
        Assert.Equal(entry.Reference, duplicate.Reference);
        Assert.NotSame(entry, duplicate);
        Assert.Same(entry, first.Domain.CatalogIdentity);
        Assert.Same(duplicate, second.Domain.CatalogIdentity);
        Assert.Same(source, first.Domain.SourceIdentity);
        Assert.Equal(5, first.Domain.SourceGeneration);
        Assert.Equal(6, replacement.Domain.SourceGeneration);
        Assert.NotEqual(first.Target, second.Target);
        Assert.NotEqual(first.Target, replacement.Target);
        Assert.NotEqual(first.Target, otherSource.Target);
        Assert.Same(first.Domain, first.Target!.Domain);
        Assert.Equal(0, first.Target.OccurrenceIndex);
        Assert.Equal(1, first.Domain.TargetCount);
    }

    /// <summary>Creates only metadata with absent source identity and raw text that must not be treated as catalog keys.</summary>
    /// <param name="compressed">The original storage flag.</param>
    /// <param name="decoded">The original decoded size.</param>
    /// <param name="stored">The original compressed size.</param>
    /// <param name="conflictingPath">Whether the catalog already assigned a distinct export name.</param>
    /// <returns>An exact occurrence that requires no cabinet fixture or file access.</returns>
    private static ArchiveCatalogEntry Entry(bool compressed = true, long decoded = 12_345, long stored = 2_345,
        bool conflictingPath = false) => new(7,
        new AssetReference("absent-cabinet", "records/identity {2}"),
        new ArchiveEntry
        {
            Directory = "..\\Authored {0}",
            Name = "voice {1}.wav",
            Volume = 3,
            Offset = 4_294_967_301,
            Size = decoded,
            CompressedSize = stored,
            IsCompressed = compressed
        }, "safe/voice {3} [record-7].wav", conflictingPath);

    /// <summary>Resolves copied property rows through the actual application display catalog.</summary>
    /// <param name="document">The existing immutable details document.</param>
    /// <param name="strings">The chosen display-language catalog.</param>
    /// <returns>The exact label-to-value projection for assertions.</returns>
    private static Dictionary<string, string> Values(StructuredDocument document, IStringCatalog strings) =>
        document.Facts.ToDictionary(property => property.Name.Resolve(strings), property => property.Value.Resolve(strings));

    /// <summary>Uses embedded English resources and the application's existing pseudo-localization path.</summary>
    /// <param name="pseudo">Whether labels and contextual prose should be expanded.</param>
    /// <returns>The actual application string catalog.</returns>
    private static IStringCatalog Strings(bool pseudo = false) => AppStrings.Create(CultureInfo.GetCultureInfo("en-US"), pseudo);
}
