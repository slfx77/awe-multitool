using System.Buffers.Binary;
using System.Text;
using AweMultitool.Core.Formats.Scene;

namespace AweMultitool.Tests.Core.Presentation;

/// <summary>Owns tiny loose TGA inputs for production generation-three scene composition.</summary>
internal sealed class SceneMapRasterFixture : IDisposable
{
    /// <summary>Creates an isolated source directory without using private corpus assets.</summary>
    internal SceneMapRasterFixture()
    {
        var root = Path.GetFullPath(Directory.CreateTempSubdirectory("awe-scene-raster-").FullName);
        var parent = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!root.StartsWith(parent, StringComparison.OrdinalIgnoreCase) ||
            !Path.GetFileName(root).StartsWith("awe-scene-raster-", StringComparison.Ordinal))
            throw new InvalidOperationException("The scene raster fixture escaped its temporary directory.");
        Root = root;
    }

    /// <summary>The exact temporary installation root owned by this fixture.</summary>
    internal string Root { get; }

    /// <summary>Writes independently encoded top-left BGRA pixels with an explicit eight-bit alpha channel.</summary>
    /// <param name="name">A fixture-owned image basename.</param>
    /// <param name="width">The positive number of columns.</param>
    /// <param name="height">The positive number of rows.</param>
    /// <param name="alpha">Exactly one original alpha value per source pixel, in row order.</param>
    /// <returns>The path opened by the production art library.</returns>
    internal string WriteTga(string name, int width, int height, ReadOnlySpan<byte> alpha)
    {
        Assert.Equal(width * height, alpha.Length);
        Assert.Equal(Path.GetFileName(name), name);
        var bytes = new byte[checked(18 + width * height * 4)];
        bytes[2] = 2;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(12), checked((ushort)width));
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(14), checked((ushort)height));
        bytes[16] = 32;
        bytes[17] = 0x28;
        for (var pixel = 0; pixel < alpha.Length; pixel++)
        {
            var offset = 18 + pixel * 4;
            bytes[offset] = 59;
            bytes[offset + 1] = 47;
            bytes[offset + 2] = 31;
            bytes[offset + 3] = alpha[pixel];
        }
        var path = Path.Combine(Root, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    /// <summary>Opens the actual loose-art resolver with the current test cancellation lifetime.</summary>
    /// <returns>A caller-owned art library whose decoded pixels drive composition and picking.</returns>
    internal SceneArtLibrary OpenArt() => SceneArtLibrary.ForScene(new SceneEntry
    {
        Path = Path.Combine(Root, "room.sb4"),
        Stem = "room",
        RelativePath = "room.sb4",
        Generation = SceneGeneration.Generation3
    }, Root, TestContext.Current.CancellationToken);

    /// <summary>Creates the independently encoded long-layout body consumed by the production reader.</summary>
    /// <param name="offset">The original source occurrence identity, independent of drawing order.</param>
    /// <param name="art">The fixture TGA path relative to the installation root.</param>
    /// <param name="x">The authored top-left column.</param><param name="y">The authored top-left row.</param>
    /// <param name="depth">The ascending painter-order key.</param>
    /// <returns>A real generation-three body record with its name and placement fields.</returns>
    internal static SceneRecord Body(int offset, string art, float x, float y, float depth)
    {
        var bytes = new byte[538];
        "2DOB"u8.CopyTo(bytes);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), 31);
        Encoding.ASCII.GetBytes(art).CopyTo(bytes, 6);
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(526), x);
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(530), y);
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(534), depth);
        return new SceneRecord
        {
            Code = "2DOB",
            Version = 31,
            Offset = offset,
            Length = bytes.Length,
            ExtraBlocks = 0,
            Data = bytes
        };
    }

    /// <summary>Preserves caller-specified file order while the compositor derives its own depth order.</summary>
    /// <param name="records">The complete original body mapping, including hidden and unresolved occurrences.</param>
    /// <returns>A memory-owned parsed room independent of the art library lifetime.</returns>
    internal static SceneDocument Scene(params SceneRecord[] records) => new()
    {
        Name = "raster room",
        Generation = SceneGeneration.Generation3,
        SelfPath = "room.sb4",
        Records = records,
        HasTerminator = true,
        BytesConsumed = 0,
        Length = 0
    };

    /// <summary>Deletes only this fixture's verified temporary directory after caller-owned art libraries retire.</summary>
    public void Dispose() => Directory.Delete(Root, recursive: true);
}
