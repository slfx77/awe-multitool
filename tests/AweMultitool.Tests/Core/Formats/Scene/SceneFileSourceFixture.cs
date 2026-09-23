using System.Buffers.Binary;
using System.Text;

namespace AweMultitool.Tests.Core.Formats.Scene;

/// <summary>Owns small scene fixtures using the layouts pinned by the existing byte-array parser regressions.</summary>
internal sealed class SceneFileSourceFixture : IDisposable
{
    internal const int PreambleLength = 260;
    internal const int CameraLength = 4170;
    private const int BlockSize = 512;
    private readonly string _root = Directory.CreateTempSubdirectory("awt-scene-source-").FullName;

    /// <summary>The only ordinary source pathname created inside this fixture's private directory.</summary>
    internal string SourcePath => Path.Combine(_root, "source.scene");

    /// <summary>The retained original's pathname after an explicitly controlled replacement.</summary>
    internal string RetiredPath => Path.Combine(_root, "retired.scene");

    /// <summary>Writes a small independent fixture without referring to installed game data.</summary>
    /// <param name="bytes">The authored scene bytes.</param>
    internal void Write(byte[] bytes) => File.WriteAllBytes(SourcePath, bytes);

    /// <summary>Constructs the dynamic, fallback and inherited-chain cases already covered by memory parsing.</summary>
    /// <param name="variant">The selected deterministic record layout.</param>
    /// <returns>A small complete scene, or the explicit missing-terminator case.</returns>
    internal static byte[] Create(string variant)
    {
        switch (variant)
        {
            case "generation2":
                var generation2 = new byte[272];
                WriteHeader(generation2, 0, "RMAC", 22);
                "camera-two"u8.CopyTo(generation2.AsSpan(6));
                return generation2;
            case "dynamic":
                var dynamicRoot = Generation3("Scenes\\Synthetic.sb4",
                    new("TOPS", 40, 1420 + 3 * BlockSize), new("KLAW", 0, 6));
                var rootOffset = PreambleLength + CameraLength;
                BinaryPrimitives.WriteUInt16LittleEndian(dynamicRoot.AsSpan(rootOffset + 866), 1);
                BinaryPrimitives.WriteUInt16LittleEndian(dynamicRoot.AsSpan(rootOffset + 868), ushort.MaxValue);
                BinaryPrimitives.WriteUInt16LittleEndian(dynamicRoot.AsSpan(rootOffset + 868 + BlockSize), 2);
                "Textures\\opaque_{0}.omt"u8.CopyTo(dynamicRoot.AsSpan(rootOffset + 6));
                return dynamicRoot;
            case "backtracking":
                var fallback = Generation3("Scenes\\Synthetic.sb4",
                    new("TOPS", 14, 188 + 39 * BlockSize), new("KLAW", 0, 6));
                // A plausible early boundary cannot close the stream; the resolver must try later blocks.
                WriteHeader(fallback, PreambleLength + CameraLength + 188, "KLAW", 0);
                return fallback;
            case "lcp-chain":
                var chain = Generation3("Scenes\\Synthetic.sb5",
                    new("METI", 43, 1432), new("LDOM", 3, 16), new("MINA", 8, 32, 24),
                    new("XCPN", 43, 1432), new("LDOM", 3, 16), new("MINA", 8, 32),
                    new("KLAW", 0, 6), new("ELDI", 0, 34), new("TNVE", 0, 6));
                var trailer = PreambleLength + CameraLength + 1432 + 16 + 32;
                WriteHeader(chain, trailer, "BOD2", 40);
                "raw{owner}-details"u8.CopyTo(chain.AsSpan(trailer + 6));
                return chain;
            case "missing-done":
                var incomplete = Generation3("Scenes\\Synthetic.sb4");
                return incomplete[..^4];
            default:
                throw new ArgumentOutOfRangeException(nameof(variant), variant, "Unknown synthetic scene layout.");
        }
    }

    /// <summary>Writes only metadata and framing around a virtual camera payload, without creating its bytes in memory.</summary>
    /// <param name="side">The square tile-map extent, within the existing camera format's accepted range.</param>
    /// <returns>The complete file length, including the unwritten zero-filled tile range.</returns>
    internal int WriteVirtualCamera(ushort side)
    {
        var header = new byte[PreambleLength + CameraLength + 4];
        "NECS"u8.CopyTo(header);
        "Scenes\\Virtual.sb4"u8.CopyTo(header.AsSpan(4));
        WriteHeader(header, PreambleLength, "RMAC", 20);
        header.AsSpan(PreambleLength + 6, 256).Fill((byte)'N');
        header[PreambleLength + 6] = 0xe9;
        header[PreambleLength + 262] = (byte)'X';
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(PreambleLength + 274), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(PreambleLength + CameraLength), side);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(PreambleLength + CameraLength + 2), side);
        var length = checked(header.Length + side * side + 4);
        using var output = new FileStream(SourcePath, FileMode.Create, FileAccess.Write, FileShare.None);
        output.SetLength(length);
        output.Write(header);
        output.Position = length - 4;
        output.Write("ENOD"u8);
        return length;
    }

    /// <summary>Writes a generation-three preamble, fixed camera, selected records and mandatory DONE framing.</summary>
    /// <param name="selfPath">The dialect-selecting path stored in the scene itself.</param>
    /// <param name="tail">The independently authored tagged lengths and optional untagged trailers.</param>
    /// <returns>The small synthetic byte-array scene.</returns>
    private static byte[] Generation3(string selfPath, params Record[] tail)
    {
        var bytes = new byte[PreambleLength + CameraLength + tail.Sum(record => record.Length + record.TrailingLength) + 4];
        "NECS"u8.CopyTo(bytes);
        Encoding.ASCII.GetBytes(selfPath, bytes.AsSpan(4));
        WriteHeader(bytes, PreambleLength, "RMAC", 20);
        "camera{main}"u8.CopyTo(bytes.AsSpan(PreambleLength + 6));
        var offset = PreambleLength + CameraLength;
        foreach (var record in tail)
        {
            WriteHeader(bytes, offset, record.DiskTag, record.Word);
            offset += record.Length + record.TrailingLength;
        }
        "ENOD"u8.CopyTo(bytes.AsSpan(offset));
        return bytes;
    }

    /// <summary>Writes the on-disk reversed class tag and its unchanged little-endian word.</summary>
    /// <param name="bytes">The authored small fixture buffer.</param>
    /// <param name="offset">The start of the selected record or deceptive trailer.</param>
    /// <param name="diskTag">The exact four bytes written on disk.</param>
    /// <param name="word">The version or field-count word following the tag.</param>
    private static void WriteHeader(byte[] bytes, int offset, string diskTag, ushort word)
    {
        Encoding.ASCII.GetBytes(diskTag, bytes.AsSpan(offset, 4));
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(offset + 4), word);
    }

    /// <summary>Deletes only the two known files and empty directory created under the verified owned temp root.</summary>
    public void Dispose()
    {
        var parent = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var root = Path.GetFullPath(_root);
        if (!root.StartsWith(parent, StringComparison.OrdinalIgnoreCase) ||
            !Path.GetFileName(root).StartsWith("awt-scene-source-", StringComparison.Ordinal))
        {
#pragma warning disable S3877 // Fail closed before deletion if fixture containment is violated; continuing disposal would be unsafe.
            throw new InvalidOperationException("The scene fixture escaped its owned temporary directory.");
#pragma warning restore S3877
        }
        File.Delete(SourcePath);
        File.Delete(RetiredPath);
        Directory.Delete(root);
    }

    /// <summary>Describes only authored framing; it does not derive lengths from the implementation under test.</summary>
    /// <param name="DiskTag">The on-disk class code.</param>
    /// <param name="Word">The original version or count word.</param>
    /// <param name="Length">The tagged chunk's independently authored length.</param>
    /// <param name="TrailingLength">Any untagged most-derived serializer bytes.</param>
    private readonly record struct Record(string DiskTag, ushort Word, int Length, int TrailingLength = 0);
}
