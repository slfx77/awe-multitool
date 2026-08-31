using System.Security.Cryptography;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Tests.Helpers;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Granny;

public sealed class Gr2BinkOracleTests(TestPaths paths)
{
    [CorpusFact]
    public void PinnedOpaqueAndAlphaMipsMatchTheShippedRuntimeOracle()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The shipped Granny runtimes require Windows.");
        Assert.SkipUnless(paths.RepoRoot is not null, "The repository root is unavailable.");

        var bfbb = paths.Build(AweGame.BattleForBikiniBottom);
        var lcp = paths.Build(AweGame.LightsCameraPants);
        Assert.SkipUnless(bfbb is not null && lcp is not null,
            "Battle for Bikini Bottom and Lights, Camera, Pants are not staged.");

        var x86Dotnet = @"C:\Program Files (x86)\dotnet\dotnet.exe";
        var oracle = new[]
        {
            Path.Combine(paths.RepoRoot, "tools", "oracle", "Granny2Oracle", "bin", "Release",
                "net10.0", "Granny2Oracle.dll"),
            Path.Combine(paths.RepoRoot, "tools", "oracle", "Granny2Oracle", "bin", "Debug",
                "net10.0", "Granny2Oracle.dll"),
        }.FirstOrDefault(File.Exists);
        var oldRuntime = bfbb.File("granny2.dll");
        var newRuntime = lcp.File("granny2.dll");
        Assert.SkipUnless(File.Exists(x86Dotnet) && oracle is not null &&
                          oldRuntime is not null && newRuntime is not null,
            "The x86 host, built Granny2Oracle, and both shipped runtimes are required.");

        var opaque = ReadMip(
            bfbb.File("Models/Items/Booty/booty01_model.GR2")!,
            expectedWidth: 256,
            expectedHeight: 256,
            expectedSubFormat: 0,
            expectedPayloadSize: 13_124,
            expectedPayloadSha256:
                "1282771cf59961963a0add26d497253bc76ac8a918af5e95df6d256bd50d70ad");
        var alpha = ReadMip(
            lcp.File("Items/Inventory/jellyicecream_model.GR2")!,
            expectedWidth: 256,
            expectedHeight: 256,
            expectedSubFormat: 5,
            expectedPayloadSize: 18_328,
            expectedPayloadSha256:
                "65fa14ba8b53d303e6002704afa73ba262b176064301449fe7f6a5b7ab880429");

        using var oldSession = new Gr2BinkOracleSession(x86Dotnet, oracle, oldRuntime);
        using var newSession = new Gr2BinkOracleSession(x86Dotnet, oracle, newRuntime);

        var opaqueOld = oldSession.Decode(
            opaque.Width, opaque.Height, opaque.SubFormat, opaque.Payload);
        var opaqueNew = newSession.Decode(
            opaque.Width, opaque.Height, opaque.SubFormat, opaque.Payload);
        Assert.Equal(256 * 256 * 4, opaqueOld.Length);
        Assert.True(opaqueOld.AsSpan().SequenceEqual(opaqueNew),
            "Granny 2.1 high-level and Granny 2.4 direct Bink decoders disagree.");
        Assert.Equal(
            "0b7bafc9b72084288a8b8b77effa38b923974ddcfaf16f53a877a594b364236e",
            Sha256(opaqueOld));
        Assert.All(Enumerable.Range(0, opaqueOld.Length / 4),
            index => Assert.Equal(0xFF, opaqueOld[(index * 4) + 3]));

        Assert.Throws<InvalidDataException>(() => oldSession.Decode(
            alpha.Width, alpha.Height, alpha.SubFormat, alpha.Payload));

        var alphaRgba = newSession.Decode(
            alpha.Width, alpha.Height, alpha.SubFormat, alpha.Payload);
        Assert.Equal(256 * 256 * 4, alphaRgba.Length);
        Assert.Equal(
            "ee9579b00905b51197033e46ad14f6ab45d736ec6ead233df84914ce55874c9a",
            Sha256(alphaRgba));
        Assert.Contains(Enumerable.Range(0, alphaRgba.Length / 4),
            index => alphaRgba[(index * 4) + 3] is > 0 and < 255);
    }

    private static MipVector ReadMip(
        string path,
        int expectedWidth,
        int expectedHeight,
        int expectedSubFormat,
        int expectedPayloadSize,
        string expectedPayloadSha256)
    {
        Assert.True(File.Exists(path), $"Pinned Granny fixture is missing: {path}");
        var container = Gr2Container.Parse(File.ReadAllBytes(path), Path.GetFileName(path));
        var tree = Gr2TypeTree.Parse(container);
        var texture = Assert.IsType<Gr2Object>(tree.RootObject["Textures"].ReadObjects()[0]);
        Assert.Equal(3, texture["Encoding"].ReadInt32());
        Assert.Equal(expectedWidth, texture["Width"].ReadInt32());
        Assert.Equal(expectedHeight, texture["Height"].ReadInt32());
        Assert.Equal(expectedSubFormat, texture["SubFormat"].ReadInt32());

        var image = Assert.IsType<Gr2Object>(texture["Images"].ReadObjects()[0]);
        var mip = Assert.IsType<Gr2Object>(image["MIPLevels"].ReadObjects()[0]);
        var pixels = mip["Pixels"].ReadObjects().ReadRaw().ToArray();
        Assert.Equal(expectedPayloadSize, pixels.Length);
        Assert.Equal(expectedPayloadSha256, Sha256(pixels));
        return new MipVector(expectedWidth, expectedHeight, expectedSubFormat, pixels);
    }

    private static string Sha256(ReadOnlySpan<byte> bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private sealed record MipVector(int Width, int Height, int SubFormat, byte[] Payload);
}
