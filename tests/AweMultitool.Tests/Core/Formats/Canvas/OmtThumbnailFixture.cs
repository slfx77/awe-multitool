using System.Buffers.Binary;
using AweMultitool.Core.Formats.Canvas;

namespace AweMultitool.Tests.Core.Formats.Canvas;

/// <summary>Owns a synthetic embedded OmCv leaf and an isolated cache directory.</summary>
internal sealed class OmtThumbnailFixture : IDisposable
{
    private readonly string _workspace;

    /// <summary>Creates unique test storage and a tiny embedded canvas with a color-keyed pixel.</summary>
    /// <param name="fileBacked">Whether the source retains an opened file instead of the fixture buffer.</param>
    public OmtThumbnailFixture(bool fileBacked = false)
    {
        // LevelAssembler searches the parent recursively for companion files. Keep that parent private too.
        _workspace = Path.Combine(AppContext.BaseDirectory, "TestOutput", "omt-thumbnail-" + Guid.NewGuid().ToString("N"));
        Root = Path.Combine(_workspace, "data");
        Directory.CreateDirectory(Root);
        Payload = CreatePayload();
        Container = new byte[Payload.Length + 64];
        Payload.CopyTo(Container, 17);
        var sourcePath = Path.Combine(Root, "source.omt");
        if (fileBacked)
        {
            File.WriteAllBytes(sourcePath, Container);
            Source = OmtTextureSource.Open(sourcePath);
        }
        else
        {
            Source = new OmtTextureSource(sourcePath, Container);
        }
        Reference = new CanvasRef
        {
            SourcePath = Source.Path,
            Name = "sprite|face",
            Origin = CanvasOrigin.LiveChunk,
            ChunkId = 42,
            Offset = 17,
            Length = Payload.Length
        };
    }

    /// <summary>The fixture-owned root, separate from application cache and source corpora.</summary>
    public string Root { get; }
    /// <summary>The dedicated cache path.</summary>
    public string CacheDirectory => Path.Combine(Root, "cache");
    /// <summary>The exact encoded leaf, independent of its containing buffer.</summary>
    public byte[] Payload { get; }
    /// <summary>The caller-owned backing buffer used to exercise snapshot isolation.</summary>
    public byte[] Container { get; }
    /// <summary>The already opened source borrowing fixture bytes or retaining a file handle.</summary>
    public OmtTextureSource Source { get; }
    /// <summary>The occurrence containing no trusted catalog header.</summary>
    public CanvasRef Reference { get; }

    /// <summary>Encodes a 3-by-2 version-one 32-bit canvas using byte-unit literal scanlines.</summary>
    /// <returns>Real OmCv bytes accepted by the existing decoder, with no external palette or companion.</returns>
    private static byte[] CreatePayload()
    {
        var bytes = new byte[64];
        "OmCv"u8.CopyTo(bytes);
        "OmGW"u8.CopyTo(bytes.AsSpan(8));
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(12), 3);
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(14), 2);
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(16), 32);
        bytes[19] = 1;
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(20), 12);
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(22), 1);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(24), 0x00ff00ff);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(30), 30);
        uint[] colors = [0x00ff00ff, 0x00112233, 0x00445566, 0x00778899, 0x00aabbcc, 0x00ddeeff];
        for (var row = 0; row < 2; row++)
        {
            var offset = 34 + row * 15;
            BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(offset), 13);
            bytes[offset + 2] = 11;
            for (var column = 0; column < 3; column++)
                BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(offset + 3 + column * 4), colors[row * 3 + column]);
        }
        return bytes;
    }

    /// <summary>Removes only this fixture's verified test-output descendant.</summary>
    public void Dispose()
    {
        var parent = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "TestOutput")) + Path.DirectorySeparatorChar;
        Assert.True(Path.GetDirectoryName(_workspace) == Path.TrimEndingDirectorySeparator(parent) &&
            Path.GetFileName(_workspace).StartsWith("omt-thumbnail-", StringComparison.Ordinal),
            "The OMT fixture escaped its test output directory.");
        Source.Dispose();
        Directory.Delete(_workspace, recursive: true);
    }
}
