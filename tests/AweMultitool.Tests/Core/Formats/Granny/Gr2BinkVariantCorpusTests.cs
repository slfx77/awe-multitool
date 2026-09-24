using System.Security.Cryptography;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Granny.Textures;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks bounded raw and scaled-RGB variants against the local native runtime without scanning the corpus.</summary>
public sealed class Gr2BinkVariantCorpusTests(TestPaths paths, ITestOutputHelper output)
{
    /// <summary>Every supported flag combination preserves the native small-mip RGB or straight-RGBA interpretation.</summary>
    [CorpusFact]
    public void RawRectangularMipsMatchTheNativeReferenceForEverySubformat()
    {
        using var session = OpenNativeReference();
        byte[] rgb =
        [
            255, 0, 0, 0, 255, 0, 0, 0, 255,
            11, 67, 109, 197, 131, 73, 3, 5, 13
        ];
        byte[] rgba =
        [
            255, 0, 0, 255, 0, 255, 0, 128, 0, 0, 255, 0,
            11, 67, 109, 7, 197, 131, 73, 231, 3, 5, 13, 255
        ];
        for (int subFormat = 0; subFormat <= 7; subFormat++)
        {
            TestContext.Current.CancellationToken.ThrowIfCancellationRequested();
            byte[] payload = (subFormat & 1) == 0 ? rgb : rgba;
            var managed = Gr2BinkTextureDecoder.Decode(payload, 3, 2, subFormat,
                cancellationToken: TestContext.Current.CancellationToken);
            var native = session.Decode(3, 2, subFormat, payload);
            Assert.Equal(3 * 2 * 4, native.Length);
            Assert.True(managed.AsSpan().SequenceEqual(native),
                $"Raw 3x2 subformat {subFormat}: managed {Hash(managed)}, native {Hash(native)}");
            output.WriteLine($"Raw 3x2 subformat {subFormat}: exact {Hash(native)}");
        }
    }

    /// <summary>Changing only the scaled-RGB flag preserves native interpretation of intact old opaque and new alpha planes.</summary>
    [CorpusFact]
    public void ScaledRgbVariantsOfPinnedPlanesMatchTheNativeReference()
    {
        var opaquePath = paths.Build(AweGame.BattleForBikiniBottom)?.File("Models/Items/Booty/booty01_model.GR2");
        var alphaPath = paths.Build(AweGame.LightsCameraPants)?.File("Items/Inventory/jellyicecream_model.GR2");
        Assert.SkipUnless(opaquePath is not null && alphaPath is not null,
            "Both pinned opaque and alpha texture fixtures are required.");
        using var session = OpenNativeReference();
        (string Path, int AuthoredSubFormat, string PayloadHash)[] fixtures =
        [
            (opaquePath, 0, "1282771cf59961963a0add26d497253bc76ac8a918af5e95df6d256bd50d70ad"),
            (alphaPath, 5, "65fa14ba8b53d303e6002704afa73ba262b176064301449fe7f6a5b7ab880429")
        ];
        foreach (var fixture in fixtures)
        {
            TestContext.Current.CancellationToken.ThrowIfCancellationRequested();
            var tree = ReadTree(fixture.Path);
            var texture = Assert.IsType<Gr2Object>(tree.RootObject["Textures"].ReadObjects()[0]);
            Assert.Equal(3, texture["Encoding"].ReadInt32());
            Assert.Equal(fixture.AuthoredSubFormat, texture["SubFormat"].ReadInt32());
            int width = texture["Width"].ReadInt32(), height = texture["Height"].ReadInt32();
            Assert.Equal(256, width);
            Assert.Equal(256, height);
            var image = Assert.IsType<Gr2Object>(texture["Images"].ReadObjects()[0]);
            byte[] payload = Pixels(Assert.IsType<Gr2Object>(image["MIPLevels"].ReadObjects()[0])).ToArray();
            Assert.Equal(fixture.PayloadHash, Hash(payload));

            // Only select scaled RGB: the authored entropy revision, alpha flag, and
            // all three/four encoded planes remain byte-for-byte unchanged.
            int subFormat = fixture.AuthoredSubFormat | 2;
            var managed = Gr2BinkTextureDecoder.Decode(payload, width, height, subFormat,
                cancellationToken: TestContext.Current.CancellationToken);
            var native = session.Decode(width, height, subFormat, payload);
            Assert.Equal(width * height * 4, native.Length);
            Assert.True(managed.AsSpan().SequenceEqual(native),
                $"{fixture.Path}: scaled-RGB subformat {subFormat}, managed {Hash(managed)}, native {Hash(native)}");
            Assert.Equal(fixture.PayloadHash, Hash(payload));
            output.WriteLine($"Scaled-RGB {width}x{height} subformat {subFormat}: exact {Hash(native)}");
        }
    }

    /// <summary>Opens only the staged LCP runtime through the separate x86 developer oracle process.</summary>
    private Gr2BinkOracleSession OpenNativeReference()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && paths.RepoRoot is not null,
            "Native differential checking requires Windows and the repository root.");
        var host = @"C:\Program Files (x86)\dotnet\dotnet.exe";
        var oracle = Path.Combine(paths.RepoRoot, "tools", "oracle", "Granny2Oracle", "bin", "Release", "net10.0", "Granny2Oracle.dll");
        var runtime = paths.Build(AweGame.LightsCameraPants)?.File("granny2.dll");
        Assert.SkipUnless(File.Exists(host) && File.Exists(oracle) && runtime is not null,
            "The x86 host, built developer oracle, and local LCP runtime are required.");
        return new Gr2BinkOracleSession(host, oracle, runtime);
    }

    /// <summary>Reads one selected fixture through the production container and reflection parsers.</summary>
    private static Gr2TypeTree ReadTree(string path) => Gr2TypeTree.Parse(Gr2Container.Parse(File.ReadAllBytes(path), Path.GetFileName(path)));

    /// <summary>Returns the authored mip bytes through either supported reflected field spelling.</summary>
    private static ReadOnlyMemory<byte> Pixels(Gr2Object mip) =>
        mip[mip.Type.Members.Any(member => member.Name == "Pixels") ? "Pixels" : "PixelBytes"].ReadObjects().ReadRaw();

    /// <summary>Identifies encoded and decoded content without saving corpus bytes.</summary>
    private static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
