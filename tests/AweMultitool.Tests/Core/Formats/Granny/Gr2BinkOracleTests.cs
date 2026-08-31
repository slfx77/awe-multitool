using System.Security.Cryptography;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Helpers;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Granny;

public sealed class Gr2BinkOracleTests(TestPaths paths)
{
    [CorpusFact]
    public void InternalBinkTextureBuildsWithSpongeBobIntoASkinnedGlb()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The shipped Granny runtime requires Windows.");
        Assert.SkipUnless(paths.RepoRoot is not null, "The repository root is unavailable.");

        var bfbb = paths.Build(AweGame.BattleForBikiniBottom);
        Assert.SkipUnless(bfbb is not null, "Battle for Bikini Bottom is not staged.");
        var x86Dotnet = @"C:\Program Files (x86)\dotnet\dotnet.exe";
        var oracle = new[]
        {
            Path.Combine(paths.RepoRoot, "tools", "oracle", "Granny2Oracle", "bin", "Release",
                "net10.0", "Granny2Oracle.dll"),
            Path.Combine(paths.RepoRoot, "tools", "oracle", "Granny2Oracle", "bin", "Debug",
                "net10.0", "Granny2Oracle.dll"),
        }.FirstOrDefault(File.Exists);
        var runtime = bfbb.File("granny2.dll");
        var modelPath = bfbb.File("Models/People/sb/SB_Model.GR2");
        Assert.SkipUnless(File.Exists(x86Dotnet) && oracle is not null &&
                          runtime is not null && modelPath is not null,
            "The x86 host, built Granny2Oracle, shipped runtime, and SpongeBob model are required.");

        using var session = new Gr2BinkOracleSession(x86Dotnet, oracle, runtime);
        var tree = Gr2TypeTree.Parse(Gr2Container.Parse(
            File.ReadAllBytes(modelPath), Path.GetFileName(modelPath)));
        var document = Gr2ModelBuilder.Build(
            tree,
            "SB_Model",
            decodeProprietaryTexture: (texture, fallback) =>
                DecodeBinkTexture(session, texture, fallback));

        Assert.NotNull(document);
        Assert.Equal(1_264, document.TriangleCount);
        Assert.Equal(59, Assert.Single(document.Skins).JointNodeIndices.Length);
        var decoded = Assert.Single(document.Textures);
        Assert.Equal(256, decoded.Width);
        Assert.Equal(256, decoded.Height);
        Assert.False(decoded.HasTransparency);
        Assert.Contains(document.Materials, material => material.TextureIndex == 0);

        var (glb, triangles) = GltfModelExporter.BuildGlbBytes(document);
        Assert.NotNull(glb);
        Assert.Equal(1_264, triangles);
        Assert.True(glb.AsSpan().IndexOf(
            new byte[] { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a }) >= 0,
            "The exported GLB did not embed the oracle-decoded PNG.");
        SkinnedGlbAssert.IsSkinned(
            glb, "SB_Model.GR2", minNodes: 120, expectedJoints: 59, expectAnimation: false);
    }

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

    private static ModelTexture? DecodeBinkTexture(
        Gr2BinkOracleSession session, Gr2Object texture, string name)
    {
        if (texture["Encoding"].ReadInt32() != 3)
        {
            return null;
        }

        var width = texture["Width"].ReadInt32();
        var height = texture["Height"].ReadInt32();
        var subFormat = texture["SubFormat"].ReadInt32();
        var image = Assert.IsType<Gr2Object>(texture["Images"].ReadObjects()[0]);
        var mip = Assert.IsType<Gr2Object>(image["MIPLevels"].ReadObjects()[0]);
        var pixelMember = mip.Type.Members.Any(member => member.Name == "Pixels")
            ? "Pixels"
            : "PixelBytes";
        var rgba = session.Decode(
            width, height, subFormat, mip[pixelMember].ReadObjects().ReadRaw().ToArray());
        var alpha = Enumerable.Range(0, rgba.Length / 4)
            .Select(index => rgba[(index * 4) + 3])
            .ToArray();
        return new ModelTexture
        {
            Name = name,
            PngBytes = ImageWriter.WritePngToMemory(width, height, rgba),
            Width = width,
            Height = height,
            HasTransparency = alpha.Any(value => value < byte.MaxValue),
            HasSoftAlpha = alpha.Any(value => value is > 0 and < byte.MaxValue),
        };
    }

    private sealed record MipVector(int Width, int Height, int SubFormat, byte[] Payload);
}
