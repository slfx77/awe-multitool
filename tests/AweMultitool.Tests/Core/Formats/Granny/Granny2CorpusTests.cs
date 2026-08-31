using AweMultitool.Core.Formats.Granny;
using AweMultitool.Tests.Helpers;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Acceptance gates for the codec-independent Granny 2 container reader.</summary>
public sealed class Granny2CorpusTests(TestPaths paths)
{
    private const int ExpectedFiles = 3_143;

    [CorpusFact]
    public void EveryGranny2ContainerHasThePinnedHeaderAndCompressionCensus()
    {
        Assert.SkipUnless(paths.Gr2Games.Count == 5, "The five Granny 2 games are not staged.");

        var files = 0;
        var sixSectionHeaders = 0;
        var eightSectionHeaders = 0;
        var uncompressedSections = 0;
        var oodle0Sections = 0;
        var oodle1Sections = 0;
        var oodle0Files = 0;
        var oodle1Files = 0;
        long relocations = 0;
        long marshalling = 0;
        var emptyTextureSections = 0;
        var populatedTextureSections = 0;
        var texturePayloadPointers = 0;
        long texturePayloadBytes = 0;

        foreach (var build in paths.Gr2Games)
        {
            foreach (var path in build.Gr2Files)
            {
                files++;
                var data = File.ReadAllBytes(path);
                var container = Gr2Container.Parse(data, Path.GetFileName(path));

                Assert.Equal(data.Length, container.TotalSize);
                Assert.True(container.RootTypeDefinition.Offset <
                    container.Sections[container.RootTypeDefinition.Section].ExpandedDataSize);
                Assert.True(container.RootObject.Offset <
                    container.Sections[container.RootObject.Section].ExpandedDataSize);

                if (container.HeaderSize == 352 && container.Sections.Count == 6)
                {
                    sixSectionHeaders++;
                }
                else if (container.HeaderSize == 440 && container.Sections.Count == 8)
                {
                    eightSectionHeaders++;
                }
                else
                {
                    Assert.Fail(
                        $"{Path.GetFileName(path)} has unexpected header " +
                        $"{container.HeaderSize}/{container.Sections.Count}.");
                }

                var compressedKinds = new HashSet<Gr2Compression>();
                var texturePayloadStarts = new HashSet<Gr2Address>();
                var uncompressedInFile = 0;
                foreach (var section in container.Sections)
                {
                    relocations += section.Relocations.Count;
                    marshalling += section.Marshalling.Count;
                    foreach (var relocation in section.Relocations.Where(relocation =>
                                 relocation.Target.Section == 5))
                    {
                        Assert.True(texturePayloadStarts.Add(relocation.Target),
                            $"{Path.GetFileName(path)} repeats section-5 payload start " +
                            $"{relocation.Target.Offset}.");
                        texturePayloadPointers++;
                    }

                    switch (section.Compression)
                    {
                        case Gr2Compression.None:
                            uncompressedInFile++;
                            uncompressedSections++;
                            Assert.Equal(5, section.Index);
                            texturePayloadBytes += section.DataSize;
                            if (section.DataSize == 0)
                            {
                                emptyTextureSections++;
                            }
                            else
                            {
                                populatedTextureSections++;
                            }
                            break;
                        case Gr2Compression.Oodle0:
                            oodle0Sections++;
                            compressedKinds.Add(section.Compression);
                            break;
                        case Gr2Compression.Oodle1:
                            oodle1Sections++;
                            compressedKinds.Add(section.Compression);
                            break;
                    }
                }

                Assert.Equal(1, uncompressedInFile);
                Assert.Single(compressedKinds);
                if (compressedKinds.Single() == Gr2Compression.Oodle0)
                {
                    oodle0Files++;
                }
                else
                {
                    oodle1Files++;
                }
            }
        }

        Assert.Equal(ExpectedFiles, files);
        Assert.Equal(1_066, sixSectionHeaders);
        Assert.Equal(2_077, eightSectionHeaders);
        Assert.Equal(ExpectedFiles, uncompressedSections);
        Assert.Equal(7_374, oodle0Sections);
        Assert.Equal(12_495, oodle1Sections);
        Assert.Equal(1_358, oodle0Files);
        Assert.Equal(1_785, oodle1Files);
        Assert.Equal(1_944_928, relocations);
        Assert.Equal(6_605, marshalling);
        Assert.Equal(2_165, emptyTextureSections);
        Assert.Equal(978, populatedTextureSections);
        Assert.Equal(1_480, texturePayloadPointers);
        Assert.Equal(43_415_444, texturePayloadBytes);
    }
}
