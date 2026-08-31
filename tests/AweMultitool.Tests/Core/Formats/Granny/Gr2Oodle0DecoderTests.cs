using System.Security.Cryptography;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Tests.Helpers;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Granny;

public sealed class Gr2Oodle0DecoderTests(TestPaths paths)
{
    [Fact]
    public void RejectsASectionTaggedWithAnotherCodec()
    {
        var section = Section(Gr2Compression.Oodle1, 36, 1);

        var error = Assert.Throws<ArgumentException>(() => Gr2Oodle0Decoder.Decode(section));

        Assert.Contains("not Oodle0", error.Message);
    }

    [Fact]
    public void RejectsAnUndersizedThreeBlockHeader()
    {
        var section = Section(Gr2Compression.Oodle0, 35, 1);

        var error = Assert.Throws<InvalidDataException>(() => Gr2Oodle0Decoder.Decode(section));

        Assert.Contains("three 12-byte block headers", error.Message);
    }

    [CorpusFact]
    public void EveryOodle0SectionInTheFiveGameCorpusExpandsToItsDeclaredSize()
    {
        Assert.SkipUnless(paths.Gr2Games.Count == 5, "The five Granny 2 games are not staged.");

        var sections = 0;
        foreach (var build in paths.Gr2Games)
        {
            foreach (var path in build.Gr2Files)
            {
                var container = Gr2Container.Parse(File.ReadAllBytes(path), Path.GetFileName(path));
                foreach (var section in container.Sections.Where(
                             section => section.Compression == Gr2Compression.Oodle0))
                {
                    var expanded = Gr2Oodle0Decoder.Decode(section);
                    Assert.Equal(section.ExpandedDataSize, expanded.Length);
                    sections++;
                }
            }
        }

        Assert.Equal(7_374, sections);
    }

    [CorpusFact]
    public void ManagedOutputMatchesBothShippedRuntimeVersionsOnPinnedSections()
    {
        var build = paths.Build(AweGame.BattleForBikiniBottom);
        Assert.SkipUnless(build is not null, "Battle for Bikini Bottom is not staged.");

        (string RelativePath, int StoredSize, int ExpandedSize, string Sha256)[] vectors =
        [
            ("Models/People/bb/bb_talk.GR2", 2_640, 8_852,
                "9acb93268d36d45f0d8bcc8db3e9e2da4f19108f5812d431f104849386307b49"),
            ("Models/People/boatbot03/Boatbot03_Walk.GR2", 2_340, 7_704,
                "35cea39b48ab4878cef201fa79b45bb9b06b9ea8253f02a3013831fd7c956640"),
            ("Models/People/Pat/pat_Model.GR2", 9_056, 40_856,
                "fc19a459822553fed33d00c030277665badc31ef07315705f42f4afd1982e837"),
            ("Models/People/sandy/Sandy_Model.GR2", 8_632, 27_600,
                "bbfbe6029985dc7d06550e45351c5382fefb88414aad1bb77651817d4a4e2677"),
            ("Models/People/sb/SB_Model.GR2", 10_344, 31_244,
                "f31dbdb809334eeff0fba30667fc0401edfccd9544679e94bf94f231364e0fb3"),
        ];

        foreach (var vector in vectors)
        {
            var path = build.File(vector.RelativePath);
            Assert.NotNull(path);
            var container = Gr2Container.Parse(File.ReadAllBytes(path), Path.GetFileName(path));
            var section = container.Sections[0];
            Assert.Equal(Gr2Compression.Oodle0, section.Compression);
            Assert.Equal(vector.StoredSize, section.DataSize);
            Assert.Equal(vector.ExpandedSize, section.ExpandedDataSize);

            var expanded = Gr2Oodle0Decoder.Decode(section);
            var actual = Convert.ToHexString(SHA256.HashData(expanded)).ToLowerInvariant();
            Assert.Equal(vector.Sha256, actual);
        }
    }

    [CorpusFact]
    public void EveryManagedOutputMatchesBothShippedRuntimesWhenTheOracleIsBuilt()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The shipped Granny runtimes require Windows.");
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
        var oldDll = paths.Build(AweGame.BattleForBikiniBottom)?.File("granny2.dll");
        var newDll = paths.Build(AweGame.Movie)?.File("granny2.dll");
        Assert.SkipUnless(File.Exists(x86Dotnet) && oracle is not null &&
                          oldDll is not null && newDll is not null,
            "The x86 host, built Granny2Oracle, and both shipped runtime versions are required.");

        using var oldRuntime = new Gr2OracleSession(x86Dotnet, oracle, oldDll);
        using var newRuntime = new Gr2OracleSession(x86Dotnet, oracle, newDll);
        var sections = 0;
        var runtimeSections = 0;

        foreach (var build in paths.Gr2Games)
        {
            foreach (var path in build.Gr2Files.Order(StringComparer.OrdinalIgnoreCase))
            {
                var container = Gr2Container.Parse(File.ReadAllBytes(path), Path.GetFileName(path));
                foreach (var section in container.Sections.Where(
                             section => section.Compression == Gr2Compression.Oodle0))
                {
                    var managed = Gr2Oodle0Decoder.Decode(section);
                    sections++;
                    if (managed.Length == 0)
                    {
                        continue;
                    }

                    var oldExpanded = oldRuntime.Decode(section);
                    var newExpanded = newRuntime.Decode(section);
                    var label = $"{Path.GetRelativePath(build.InstalledDir, path)} section {section.Index}";
                    Assert.True(managed.AsSpan().SequenceEqual(oldExpanded),
                        $"Managed output differs from Granny 2.1 for {label}.");
                    Assert.True(managed.AsSpan().SequenceEqual(newExpanded),
                        $"Managed output differs from Granny 2.4 for {label}.");
                    runtimeSections++;
                }
            }
        }

        Assert.Equal(7_374, sections);
        Assert.Equal(3_734, runtimeSections);
    }

    private static Gr2Section Section(Gr2Compression compression, int storedSize, int expandedSize) =>
        new()
        {
            Index = 2,
            Compression = compression,
            DataOffset = 0,
            DataSize = storedSize,
            ExpandedDataSize = expandedSize,
            Alignment = 4,
            First16Bit = 0,
            First8Bit = 0,
            RelocationsOffset = 0,
            Relocations = [],
            MarshallingOffset = 0,
            Marshalling = [],
            Data = new byte[storedSize],
        };

}
