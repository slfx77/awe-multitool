using System.Security.Cryptography;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Tests.Helpers;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Granny;

public sealed class Gr2Oodle1DecoderTests(TestPaths paths)
{
    [CorpusFact]
    public void DecodesAKnownNightyNightmareSectionByteExactly()
    {
        var build = paths.Build(AweGame.NightyNightmare);
        var path = build?.File("models/bargnmart/bargnmart_destroy.GR2");
        Assert.SkipUnless(path is not null, "The Nighty Nightmare corpus is not staged.");

        var container = Gr2Container.Parse(File.ReadAllBytes(path), Path.GetFileName(path));
        var section = container.Sections[0];
        Assert.Equal(Gr2Compression.Oodle1, section.Compression);

        var expanded = Gr2Oodle1Decoder.Decode(section);

        Assert.Equal(section.ExpandedDataSize, expanded.Length);
        Assert.Equal(
            "D717DA5163C240543C532A2505C5F6A46CB910279C5AEC5DE20705080AACCAA4",
            Convert.ToHexString(SHA256.HashData(expanded)));
    }

    [CorpusFact]
    public void EveryOodle1SectionInTheFiveGameCorpusExpandsToItsDeclaredSize()
    {
        Assert.SkipUnless(paths.Gr2Games.Count == 5, "The five Granny 2 games are not staged.");

        var sections = 0;
        foreach (var build in paths.Gr2Games)
        {
            foreach (var path in build.Gr2Files)
            {
                var container = Gr2Container.Parse(File.ReadAllBytes(path), Path.GetFileName(path));
                foreach (var section in container.Sections.Where(
                             section => section.Compression == Gr2Compression.Oodle1))
                {
                    var expanded = Gr2Oodle1Decoder.Decode(section);
                    Assert.Equal(section.ExpandedDataSize, expanded.Length);
                    sections++;
                }
            }
        }

        Assert.Equal(12_495, sections);
    }

    [CorpusFact]
    public void EveryManagedOutputMatchesTheShippedRuntimeWhenTheOracleIsBuilt()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The shipped Granny runtime requires Windows.");
        Assert.SkipUnless(paths.RepoRoot is not null && paths.Gr2Games.Count == 5,
            "The repository and five Granny 2 games are not staged.");

        var x86Dotnet = @"C:\Program Files (x86)\dotnet\dotnet.exe";
        var oracle = new[]
        {
            Path.Combine(paths.RepoRoot, "tools", "oracle", "Granny2Oracle", "bin", "Debug",
                "net10.0", "Granny2Oracle.dll"),
            Path.Combine(paths.RepoRoot, "tools", "oracle", "Granny2Oracle", "bin", "Release",
                "net10.0", "Granny2Oracle.dll"),
        }.FirstOrDefault(File.Exists);
        var runtime = paths.Build(AweGame.Movie)?.File("granny2.dll");
        Assert.SkipUnless(File.Exists(x86Dotnet) && oracle is not null && runtime is not null,
            "The x86 host, built Granny2Oracle, and Granny 2.4 runtime are required.");

        using var oracleSession = new Gr2OracleSession(x86Dotnet, oracle, runtime);
        var sections = 0;
        var runtimeSections = 0;
        foreach (var build in paths.Gr2Games)
        {
            foreach (var path in build.Gr2Files.Order(StringComparer.OrdinalIgnoreCase))
            {
                var container = Gr2Container.Parse(File.ReadAllBytes(path), Path.GetFileName(path));
                foreach (var section in container.Sections.Where(
                             section => section.Compression == Gr2Compression.Oodle1))
                {
                    var managed = Gr2Oodle1Decoder.Decode(section);
                    sections++;
                    if (managed.Length == 0)
                    {
                        continue;
                    }

                    var runtimeExpanded = oracleSession.Decode(section);
                    var label =
                        $"{Path.GetRelativePath(build.InstalledDir, path)} section {section.Index}";
                    Assert.True(managed.AsSpan().SequenceEqual(runtimeExpanded),
                        $"Managed output differs from Granny 2.4 for {label}.");
                    runtimeSections++;
                }
            }
        }

        Assert.Equal(12_495, sections);
        Assert.Equal(5_797, runtimeSections);
    }

    [Fact]
    public void RejectsAnInvalidStopOrder()
    {
        var error = Assert.Throws<InvalidDataException>(() =>
            Gr2Oodle1Decoder.Decompress([0], expandedSize: 1, first16Bit: 1, first8Bit: 0));

        Assert.Contains("stops are invalid", error.Message);
    }

    [Fact]
    public void RejectsATruncatedNonEmptyStream()
    {
        var error = Assert.Throws<InvalidDataException>(() =>
            Gr2Oodle1Decoder.Decompress(new byte[36], expandedSize: 1, first16Bit: 0, first8Bit: 0));

        Assert.Contains("too short", error.Message);
    }
}
