using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Granny;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Acceptance gates for the open Granny 2 texture encodings.</summary>
public sealed class Gr2TextureCorpusTests(TestPaths paths)
{
    [CorpusFact]
    public void EveryRawAndS3tcTextureDecodesToItsDeclaredTopMip()
    {
        Assert.SkipUnless(paths.Gr2Games.Count == 5, "The five Granny 2 games are not staged.");

        var raw = 0;
        var s3tc = 0;
        var decoded = 0;
        foreach (var build in paths.Gr2Games)
        {
            foreach (var path in build.Gr2Files)
            {
                var container = Gr2Container.Parse(File.ReadAllBytes(path), Path.GetFileName(path));
                var tree = Gr2TypeTree.Parse(container);
                var textures = tree.RootObject["Textures"].ReadObjects();
                for (var index = 0; index < textures.Count; index++)
                {
                    var source = Assert.IsType<Gr2Object>(textures[index]);
                    var encoding = source["Encoding"].ReadInt32();
                    raw += encoding == 1 ? 1 : 0;
                    s3tc += encoding == 2 ? 1 : 0;

                    var texture = Gr2TextureDecoder.Decode(source, $"texture{index + 1}",
                        cancellationToken: TestContext.Current.CancellationToken);
                    if (encoding is not (1 or 2))
                    {
                        Assert.Null(texture);
                        continue;
                    }

                    Assert.NotNull(texture);
                    Assert.Equal(source["Width"].ReadInt32(), texture!.Width);
                    Assert.Equal(source["Height"].ReadInt32(), texture.Height);
                    Assert.True(ImageWriter.IsPng(texture.PngBytes));
                    decoded++;
                }
            }
        }

        Assert.Equal(21, raw);
        Assert.Equal(6, s3tc);
        Assert.Equal(raw + s3tc, decoded);
    }

    [CorpusFact]
    public void ManagedExporterWritesAllOpenTexturesAndOnlyCountsProprietaryBink()
    {
        Assert.SkipUnless(paths.Gr2Games.Count == 5, "The five Granny 2 games are not staged.");

        var outputRoot = Path.Combine(
            Path.GetTempPath(), $"awe-gr2-textures-{Guid.NewGuid():N}");
        Directory.CreateDirectory(outputRoot);
        try
        {
            var raw = 0;
            var s3tc = 0;
            var decoded = 0;
            var bink = 0;
            var unsupported = 0;
            var destinations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var build in paths.Gr2Games)
            {
                var buildOutput = Path.Combine(outputRoot, build.Game.ToString());
                foreach (var path in build.Gr2Files)
                {
                    var container = Gr2Container.Parse(
                        File.ReadAllBytes(path), Path.GetFileName(path));
                    var tree = Gr2TypeTree.Parse(container);
                    var relativeSource = GrannyExportLayout.RelativeSourcePath(
                        path, build.InstalledDir);
                    foreach (var item in GrannyTextureExporter.FromGranny2(tree))
                    {
                        switch (item.Kind)
                        {
                            case GrannyTextureExportKind.Decoded:
                                raw += item.Encoding == 1 ? 1 : 0;
                                s3tc += item.Encoding == 2 ? 1 : 0;
                                var destination = GrannyTextureExporter.Write(
                                    item, buildOutput, relativeSource);
                                Assert.True(destinations.Add(destination), destination);
                                Assert.True(ImageWriter.IsPng(File.ReadAllBytes(destination)));
                                decoded++;
                                break;
                            case GrannyTextureExportKind.ProprietaryBink:
                                Assert.Equal(3, item.Encoding);
                                Assert.Null(item.Texture);
                                bink++;
                                break;
                            default:
                                unsupported++;
                                break;
                        }
                    }
                }
            }

            Assert.Equal(21, raw);
            Assert.Equal(6, s3tc);
            Assert.Equal(27, decoded);
            Assert.Equal(1_453, bink);
            Assert.Equal(0, unsupported);
            Assert.Equal(
                decoded,
                Directory.GetFiles(outputRoot, "*.png", SearchOption.AllDirectories).Length);
        }
        finally
        {
            Directory.Delete(outputRoot, true);
        }
    }
}
