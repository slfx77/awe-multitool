using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.IO;

namespace AweMultitool.Core.Formats.Mesh.Omt;

/// <summary>Adapts borrowed compatibility bytes and retained file leaves to one geometry conversion path.</summary>
/// <remarks>This scoped adapter owns neither its span nor its source. Parsed shapes, materials, and textures
/// own their resulting data; file cursors close before their decoded results leave the adapter.</remarks>
internal readonly ref struct OmSceneInput
{
    private readonly BorrowedBinaryReader _reader;
    private readonly OmSceneSource? _source;
    private readonly CancellationToken _cancellationToken;
    private readonly CancellationTokenSource? _linkedCancellation;

    /// <summary>Reads the directory from an existing borrowed container without copying its bytes.</summary>
    /// <param name="bytes">Caller-owned bytes kept unchanged for the synchronous conversion.</param>
    internal OmSceneInput(ReadOnlySpan<byte> bytes)
    {
        _reader = new BorrowedBinaryReader(bytes);
        Entries = OmtFile.ReadCore(_reader).Entries;
    }

    /// <summary>Borrows an already opened directory and passes cancellation to each bounded leaf parser.</summary>
    /// <param name="source">The retained container which outlives conversion.</param>
    /// <param name="cancellationToken">The caller's parse and conversion lifetime.</param>
    internal OmSceneInput(OmSceneSource source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        source.SourceCancellationToken.ThrowIfCancellationRequested();
        _source = source;
        if (source.SourceCancellationToken.CanBeCanceled && cancellationToken.CanBeCanceled &&
            source.SourceCancellationToken != cancellationToken)
        {
            _linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                source.SourceCancellationToken, cancellationToken);
            _cancellationToken = _linkedCancellation.Token;
        }
        else _cancellationToken = cancellationToken.CanBeCanceled ? cancellationToken : source.SourceCancellationToken;
        Entries = source.Entries;
    }

    /// <summary>Gets the same ordered entries used by material lookup and selected-shape conversion.</summary>
    internal IReadOnlyList<ArchiveEntry> Entries { get; }

    /// <summary>Gets the linked source/request lifetime for shared geometry preparation loops.</summary>
    internal CancellationToken CancellationToken => _cancellationToken;

    /// <summary>Checks cancellation between conversion stages as well as during leaf parsing.</summary>
    internal void CheckCancellation() => _cancellationToken.ThrowIfCancellationRequested();

    /// <summary>Releases only the optional linked token; the source and borrowed bytes remain caller-owned.</summary>
    public void Dispose() => _linkedCancellation?.Dispose();

    /// <summary>Parses one bounded shape occurrence without copying its encoded bytes.</summary>
    /// <param name="entry">The shape's original directory occurrence.</param>
    /// <returns>Owned authored geometry and links.</returns>
    internal OmShape ReadShape(ArchiveEntry entry)
    {
        CheckCancellation();
        if (_source is null) return OmShapeFile.Parse(_reader.Slice(entry.Offset, entry.Size), entry.Name);
        using var stream = _source.OpenRead(entry, _cancellationToken);
        return OmShapeFile.Parse(stream, entry.Name, _cancellationToken);
    }

    /// <summary>Parses one bounded material occurrence through the same field parser for both source kinds.</summary>
    /// <param name="entry">The material's original directory occurrence.</param>
    /// <returns>The owned material values and original canvas link.</returns>
    internal OmMaterial ReadMaterial(ArchiveEntry entry)
    {
        CheckCancellation();
        if (_source is null) return OmMaterialFile.Parse(_reader.Slice(entry.Offset, entry.Size), entry.Name);
        using var stream = _source.OpenRead(entry, _cancellationToken);
        return OmMaterialFile.Parse(stream, entry.Name, _cancellationToken);
    }

    /// <summary>Decodes and encodes a bounded canvas while preserving the original binary alpha policy.</summary>
    /// <param name="entry">The canvas's original directory occurrence.</param>
    /// <returns>A PNG-backed model texture independent of the input cursor.</returns>
    internal ModelTexture ReadTexture(ArchiveEntry entry)
    {
        CheckCancellation();
        if (_source is null) return CanvasTexture.Create(_reader.Slice(entry.Offset, entry.Size), entry);
        using var stream = _source.OpenRead(entry, _cancellationToken);
        return CanvasTexture.Create(stream, entry, _cancellationToken);
    }
}
