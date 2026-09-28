// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Supplies occurrence-aware virtual ASE companions and observes each opened stream independently of source ownership.</summary>
internal sealed class AseSourceAppearanceFixture : IAssetSource
{
    private readonly Dictionary<AssetReference, (AssetEntry Entry, byte[] Bytes)> _entries = [];

    /// <inheritdoc />
    public string Id => "ase-appearance-fixture";
    /// <inheritdoc />
    public string DisplayName => "Virtual ASE appearance";
    /// <inheritdoc />
    public StringComparer PathComparer => StringComparer.Ordinal;
    /// <summary>Whether the caller explicitly retired the source.</summary>
    internal bool Disposed { get; private set; }
    /// <summary>Counts source catalog enumeration without treating a stream open as an enumeration.</summary>
    internal int Enumerations { get; private set; }
    /// <summary>Records the exact source occurrence and stream lifetime of every payload read.</summary>
    internal List<(AssetReference Reference, TrackedStream Stream)> Opened { get; } = [];
    /// <summary>An optional read callback used to interrupt preparation after an input has opened.</summary>
    internal Action<AssetReference>? OnRead { get; set; }

    /// <summary>Registers UTF-8 source text without creating or granting access to a filesystem path.</summary>
    internal AssetEntry Add(string path, string text, string? occurrence = null) =>
        Add(path, Encoding.UTF8.GetBytes(text), occurrence);

    /// <summary>Registers exact source bytes, including separately addressable repeated archive entries.</summary>
    internal AssetEntry Add(string path, byte[] bytes, string? occurrence = null)
    {
        var entry = new AssetEntry(new AssetReference(Id, path, occurrence), bytes.Length);
        _entries.Add(entry.Reference, (entry, bytes));
        return entry;
    }

    /// <summary>Enumerates only this retained source's metadata and checks cancellation for every entry.</summary>
    public async IAsyncEnumerable<AssetEntry> EnumerateAsync(string? prefix = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Disposed, this);
        Enumerations++;
        await Task.CompletedTask;
        foreach (var item in _entries.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (prefix is null || item.Entry.Reference.Path.StartsWith(prefix, StringComparison.Ordinal))
                yield return item.Entry;
        }
    }

    /// <summary>Opens the exact catalog occurrence with a separately disposable read cursor.</summary>
    public ValueTask<Stream> OpenReadAsync(AssetReference reference, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        var stream = new TrackedStream(_entries[reference].Bytes, () => OnRead?.Invoke(reference));
        Opened.Add((reference, stream));
        return ValueTask.FromResult<Stream>(stream);
    }

    /// <summary>Records only source-owner retirement; readers must retire their own opened cursors.</summary>
    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return ValueTask.CompletedTask;
    }

    /// <summary>Authors one material and triangle, optionally adding UVs and a second Z-up animation pose.</summary>
    internal static string Ase(bool textured, string? bitmap = null, bool animated = false)
    {
        var material = "*MATERIAL_LIST { *MATERIAL_COUNT 1 *MATERIAL 0 { " +
            "*MATERIAL_NAME \"surface\" *MATERIAL_DIFFUSE 0.2 0.4 0.6 " +
            (bitmap is null ? "" : "*MAP_DIFFUSE { *BITMAP \"" + bitmap + "\" } ") + "} }\n";
        return "*3DSMAX_ASCIIEXPORT 200\n" + material +
            "*GEOMOBJECT {\n*NODE_NAME \"mesh\"\n*MATERIAL_REF 0\n" + Mesh(textured, 0, 0) +
            (animated ? Mesh(textured, 4800, 2) : "") + "\n}";
    }

    /// <summary>Authors a complete source triangle with an unused point and deliberately nontrivial texture coordinates.</summary>
    private static string Mesh(bool textured, int ticks, int height) =>
        "*MESH {\n*TIMEVALUE " + ticks.ToString(CultureInfo.InvariantCulture) + "\n" +
        "*MESH_NUMVERTEX 4\n*MESH_NUMFACES 1\n*MESH_VERTEX_LIST {\n" +
        "*MESH_VERTEX 0 0 0 " + height.ToString(CultureInfo.InvariantCulture) + "\n" +
        "*MESH_VERTEX 1 1 0 " + height.ToString(CultureInfo.InvariantCulture) + "\n" +
        "*MESH_VERTEX 2 0 1 " + (height + 2).ToString(CultureInfo.InvariantCulture) + "\n" +
        "*MESH_VERTEX 3 0 4 " + height.ToString(CultureInfo.InvariantCulture) + "\n}\n" + """
        *MESH_FACE_LIST { *MESH_FACE 0: A: 0 B: 1 C: 2 AB: 1 BC: 1 CA: 1 *MESH_MTLID 0 }
        *MESH_NORMALS {
            *MESH_FACENORMAL 0 0 0 1
            *MESH_VERTEXNORMAL 0 0 0 1
            *MESH_VERTEXNORMAL 1 0 0 1
            *MESH_VERTEXNORMAL 2 0 0 1
        }
        """ + (textured ? """

        *MESH_NUMTVERTEX 3
        *MESH_NUMTVFACES 1
        *MESH_TVERTLIST {
            *MESH_TVERT 0 0.1 0.2 0
            *MESH_TVERT 1 1.25 0.4 0
            *MESH_TVERT 2 0.6 0.8 0
        }
        *MESH_TFACELIST { *MESH_TFACE 0 0 1 2 }
        """ : "") + "\n}\n";

    /// <summary>Encodes a uniform two-pixel image independently of production texture preparation.</summary>
    internal static byte[] Png(Rgba32 color)
    {
        using var image = new Image<Rgba32>(2, 1, color);
        using var stream = new MemoryStream();
        image.SaveAsPng(stream);
        return stream.ToArray();
    }

    /// <summary>Encodes a minimal OMT with independent shape and canvas identities; shape payload decoding is unnecessary.</summary>
    internal static byte[] Container(string shape, string canvas, Rgba32 color, bool duplicateCanvas = false)
    {
        using var stream = new MemoryStream();
        stream.Write("0MF2"u8);
        Word(stream, 0);
        var payload = Canvas(color);
        var canvasOffset = checked((int)stream.Position);
        stream.Write(payload);
        var directory = checked((int)stream.Position);
        Word(stream, 2);
        stream.Write("3DSh"u8);
        Word(stream, 1);
        Entry(stream, 1, canvasOffset, 0, shape);
        stream.Write("Canv"u8);
        Word(stream, duplicateCanvas ? 2 : 1);
        Entry(stream, 42, canvasOffset, payload.Length, canvas);
        if (duplicateCanvas) Entry(stream, 43, canvasOffset, payload.Length, canvas);
        Word(stream, 0);
        var bytes = stream.ToArray();
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(4), directory);
        return bytes;
    }

    /// <summary>Encodes one opaque version-one 32-bit OmCv pixel using a literal scanline.</summary>
    private static byte[] Canvas(Rgba32 color)
    {
        var bytes = new byte[41];
        "OmCv"u8.CopyTo(bytes);
        "OmGW"u8.CopyTo(bytes.AsSpan(8));
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(12), 1);
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(14), 1);
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(16), 32);
        bytes[19] = 1;
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(20), 4);
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(22), 1);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(24), 0x00ff00ff);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(30), 7);
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(34), 5);
        bytes[36] = 3;
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(37),
            (uint)(color.R << 16 | color.G << 8 | color.B));
        return bytes;
    }

    /// <summary>Writes one original directory entry, including its distinct native chunk identity.</summary>
    private static void Entry(Stream stream, int id, int offset, int length, string name)
    {
        Word(stream, id);
        Word(stream, offset);
        Word(stream, length);
        var text = Encoding.ASCII.GetBytes(name);
        stream.WriteByte(checked((byte)text.Length));
        stream.Write(text);
    }

    /// <summary>Writes one big-endian container word without invoking production serialization.</summary>
    private static void Word(Stream stream, int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        stream.Write(bytes);
    }

    /// <summary>Tracks stream retirement and permits cancellation exactly after a cursor has been acquired.</summary>
    internal sealed class TrackedStream(byte[] bytes, Action onRead) : MemoryStream(bytes, writable: false)
    {
        /// <summary>Whether preparation retired this input independently of the retained source.</summary>
        internal bool Disposed { get; private set; }

        /// <summary>Runs the fixture callback before ordinary synchronous reads.</summary>
        public override int Read(byte[] buffer, int offset, int count)
        {
            onRead();
            return base.Read(buffer, offset, count);
        }

        /// <summary>Runs the fixture callback before span-based synchronous reads.</summary>
        public override int Read(Span<byte> buffer)
        {
            onRead();
            return base.Read(buffer);
        }

        /// <summary>Runs the fixture callback before asynchronous reads and observes the caller's cancellation.</summary>
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            onRead();
            return base.ReadAsync(buffer, cancellationToken);
        }

        /// <summary>Records retirement before releasing this cursor's borrowed bytes.</summary>
        protected override void Dispose(bool disposing)
        {
            if (disposing) Disposed = true;
            base.Dispose(disposing);
        }
    }
}
