using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Presentation.Data;
using Slfx77.Multitool.Core.Localization;

namespace AweMultitool.Tests.Core.Presentation;

/// <summary>Checks the name an archive's Overview gives its family against the application's shipped English texts.</summary>
public sealed class ArchiveOverviewDetectedTests
{
    private static readonly JsonSerializerOptions FixtureJson = new() { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };

    [Theory]
    [InlineData(ArchiveSourceKind.Omt, "OMT archive")]
    [InlineData(ArchiveSourceKind.InstallShield, "InstallShield cabinet")]
    [InlineData(ArchiveSourceKind.DiscImage, "Disc image")]
    public void AnArchiveIsNamedAfterItsFamily(ArchiveSourceKind kind, string expected)
    {
        var strings = Strings();

        var fact = SourceOverviewPresentation.Detected(kind, strings);

        Assert.Equal("Detected", fact.Label.Resolve(strings));
        Assert.Equal(expected, fact.Value);
    }

    [Fact]
    public void EveryArchiveFamilyHasItsOwnName()
    {
        var strings = Strings();

        var names = Enum.GetValues<ArchiveSourceKind>()
            .Select(kind => SourceOverviewPresentation.Detected(kind, strings).Value)
            .ToList();

        // A key the catalog lacks comes back as the key itself.
        Assert.All(names, name => Assert.DoesNotContain("Data.Overview.", name, StringComparison.Ordinal));
        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void AFamilyWithoutANameIsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            SourceOverviewPresentation.Detected((ArchiveSourceKind)99, Strings()));
    }

    /// <summary>Loads the embedded application texts, so a missing key fails these checks.</summary>
    /// <returns>A Shared catalog over the application's distributed English resources.</returns>
    private static StringCatalog Strings()
    {
        using var stream = typeof(ArchiveSourceKind).Assembly.GetManifestResourceStream("AweMultitool.Resources.en-US.json")!;
        var strings = JsonSerializer.Deserialize<Dictionary<string, string>>(stream, FixtureJson)!;
        return new StringCatalog(new Dictionary<string, IReadOnlyDictionary<string, string>> { ["en-US"] = strings },
            CultureInfo.GetCultureInfo("en-US"));
    }
}
