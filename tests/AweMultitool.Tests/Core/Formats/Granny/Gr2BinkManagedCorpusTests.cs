using System.Security.Cryptography;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Granny.Textures;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks the managed texture implementation against independent native pixels and real model preparation.</summary>
public sealed class Gr2BinkManagedCorpusTests(TestPaths paths, ITestOutputHelper output)
{
    /// <summary>Both entropy revisions match previously pinned native output without loading a runtime DLL.</summary>
    [CorpusFact]
    public void ManagedOldRevisionMatchesPinnedNativePixelsAndProductionPng()
    {
        CheckPinned(AweGame.BattleForBikiniBottom, "Models/Items/Booty/booty01_model.GR2", 0,
            "1282771cf59961963a0add26d497253bc76ac8a918af5e95df6d256bd50d70ad",
            "0b7bafc9b72084288a8b8b77effa38b923974ddcfaf16f53a877a594b364236e");
    }

    /// <summary>The newer alpha codec matches its independent pinned reference through the production PNG path.</summary>
    [CorpusFact]
    public void ManagedNewRevisionMatchesPinnedNativePixelsAndProductionPng()
    {
        CheckPinned(AweGame.LightsCameraPants, "Items/Inventory/jellyicecream_model.GR2", 5,
            "65fa14ba8b53d303e6002704afa73ba262b176064301449fe7f6a5b7ab880429",
            "ee9579b00905b51197033e46ad14f6ab45d736ec6ead233df84914ce55874c9a");
    }

    /// <summary>Production model preparation supplies embedded pixels and retains the authored skinned geometry.</summary>
    [CorpusFact]
    public void SpongeBobPreparesEmbeddedTextureWithoutAProprietaryCallback()
    {
        var modelPath = paths.Build(AweGame.BattleForBikiniBottom)?.File("Models/People/sb/SB_Model.GR2");
        Assert.SkipUnless(modelPath is not null, "The SpongeBob model fixture is not staged.");
        var tree = ReadTree(modelPath);
        var document = Assert.IsType<LegacyModelDocument>(Gr2ModelBuilder.Build(tree, "SB_Model",
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(1_264, document.TriangleCount);
        Assert.Equal(59, Assert.Single(document.Skins).JointNodeIndices.Length);
        var texture = Assert.Single(document.Textures);
        Assert.Equal(256, texture.Width);
        Assert.Equal(256, texture.Height);
        Assert.Contains(document.Materials, material => material.TextureIndex == 0);
    }

    /// <summary>Every staged encoding-3 mip is compared with the local shipped runtime in a separate developer process.</summary>
    [CorpusFact]
    public void EveryBinkMipMatchesTheNativeReference()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && paths.RepoRoot is not null,
            "Native differential checking requires Windows and the repository root.");
        Assert.SkipUnless(paths.Gr2Games.Count == 5, "The five Granny 2 games are not staged.");
        var host = @"C:\Program Files (x86)\dotnet\dotnet.exe";
        var oracle = Path.Combine(paths.RepoRoot, "tools", "oracle", "Granny2Oracle", "bin", "Release", "net10.0", "Granny2Oracle.dll");
        var runtime = paths.Build(AweGame.LightsCameraPants)?.File("granny2.dll");
        Assert.SkipUnless(File.Exists(host) && File.Exists(oracle) && runtime is not null,
            "The x86 host, built developer oracle, and local reference runtime are required.");
        using var session = new Gr2BinkOracleSession(host, oracle, runtime);
        int textures = 0, mips = 0;
        var formats = new SortedDictionary<int, int>();
        foreach (var build in paths.Gr2Games)
        {
            foreach (var path in build.Gr2Files)
            {
                TestContext.Current.CancellationToken.ThrowIfCancellationRequested();
                var tree = ReadTree(path);
                foreach (var source in tree.RootObject["Textures"].ReadObjects())
                {
                    if (source is null || source["Encoding"].ReadInt32() != 3) continue;
                    int subFormat = source["SubFormat"].ReadInt32();
                    int width = source["Width"].ReadInt32(), height = source["Height"].ReadInt32();
                    var image = Assert.IsType<Gr2Object>(source["Images"].ReadObjects()[0]);
                    foreach (var mip in image["MIPLevels"].ReadObjects())
                    {
                        var payload = Pixels(Assert.IsType<Gr2Object>(mip));
                        var managed = Gr2BinkTextureDecoder.Decode(payload, width, height, subFormat,
                            cancellationToken: TestContext.Current.CancellationToken);
                        var native = session.Decode(width, height, subFormat, payload.ToArray());
                        Assert.True(managed.AsSpan().SequenceEqual(native),
                            $"{path}: {width}x{height}, subformat {subFormat}, managed {Hash(managed)}, native {Hash(native)}");
                        mips++;
                        width = Math.Max(1, width / 2);
                        height = Math.Max(1, height / 2);
                    }
                    textures++;
                    formats[subFormat] = formats.GetValueOrDefault(subFormat) + 1;
                }
            }
            output.WriteLine($"{build.Game}: cumulative {textures} textures and {mips} exact mips");
        }
        Assert.Equal(1_453, textures);
        Assert.True(mips >= textures);
        output.WriteLine($"Subformats: {string.Join(", ", formats.Select(pair => $"{pair.Key}={pair.Value}"))}");
    }

    /// <summary>Checks immutable fixture identity, codec bytes, and the reader's PNG publication path.</summary>
    private void CheckPinned(AweGame game, string relative, int subFormat, string payloadHash, string rgbaHash)
    {
        var path = paths.Build(game)?.File(relative);
        Assert.SkipUnless(path is not null, $"The {game} pinned texture fixture is not staged.");
        var tree = ReadTree(path);
        var texture = Assert.IsType<Gr2Object>(tree.RootObject["Textures"].ReadObjects()[0]);
        Assert.Equal(subFormat, texture["SubFormat"].ReadInt32());
        var image = Assert.IsType<Gr2Object>(texture["Images"].ReadObjects()[0]);
        var mip = Assert.IsType<Gr2Object>(image["MIPLevels"].ReadObjects()[0]);
        var pixels = Pixels(mip);
        Assert.Equal(payloadHash, Hash(pixels.Span));
        var decoded = Gr2BinkTextureDecoder.Decode(pixels, 256, 256, subFormat,
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(rgbaHash, Hash(decoded));
        var prepared = Assert.IsType<ModelTexture>(Gr2TextureDecoder.Decode(texture, relative,
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(decoded, LooseImageFile.Decode(prepared.PngBytes, relative).Rgba);
    }

    /// <summary>Parses a caller-selected corpus file through the production container and reflection readers.</summary>
    private static Gr2TypeTree ReadTree(string path) => Gr2TypeTree.Parse(Gr2Container.Parse(File.ReadAllBytes(path), Path.GetFileName(path)));

    /// <summary>Returns the borrowed payload through either supported reflected field spelling.</summary>
    private static ReadOnlyMemory<byte> Pixels(Gr2Object mip) =>
        mip[mip.Type.Members.Any(member => member.Name == "Pixels") ? "Pixels" : "PixelBytes"].ReadObjects().ReadRaw();

    /// <summary>Formats exact decoded or encoded content identity without storing corpus bytes in the repository.</summary>
    private static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
