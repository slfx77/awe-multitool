using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Localization;
using Slfx77.Multitool.Core.IO;

namespace AweMultitool.Core.Formats.Scene;

/// <summary>
///     The chapter index the generation-3 games ship beside their scenes: <c>.loc</c>.
/// </summary>
/// <remarks>
///     <para>
///         A <c>u16</c> count, then that many 258-byte entries of a <c>u16</c> flag and a 256-byte path
///         slot padded with <c>0xCC</c>. The whole file is <c>2 + 258 * count</c> bytes, which holds for
///         all 38 indexes — 12 in <i>The SpongeBob SquarePants Movie</i> and 26 in
///         <i>Lights, Camera, Pants!</i> — and is the only integrity check the format offers.
///     </para>
///     <para>
///         The count really is 16-bit: read as a <c>u32</c> the arithmetic leaves two bytes over on every
///         file.
///     </para>
/// </remarks>
public sealed class ChapterIndex
{
    /// <summary>A flag and a fixed path slot.</summary>
    private const int EntryLength = 2 + 256;

    /// <summary>What a start scene's path is prefixed with, beside its flag.</summary>
    private const char StartMarker = '*';

    /// <summary>
    ///     More entries than this means the file is not a chapter index. The longest ships 26.
    /// </summary>
    private const int MaxPlausibleScenes = 4096;

    private ChapterIndex(string name, IReadOnlyList<ChapterScene> scenes)
    {
        Name = name;
        Scenes = scenes;
    }

    /// <summary>The name this index was parsed under, for error messages.</summary>
    public string Name { get; }

    /// <summary>Every scene the chapter lists, in file order.</summary>
    public IReadOnlyList<ChapterScene> Scenes { get; }

    /// <summary>The scene the chapter opens on, or null when it names none.</summary>
    public ChapterScene? Start => Scenes.FirstOrDefault(static scene => scene.IsStart);

    /// <summary>Whether these bytes are a chapter index, judged by the length its count implies.</summary>
    public static bool IsChapterIndex(ReadOnlySpan<byte> data)
        => IsChapterIndex(new BorrowedBinaryReader(data));

    /// <summary>Checks the declared chapter extent without buffering the file or changing its position.</summary>
    /// <param name="stream">A borrowed readable, seekable stream at the start of the chapter payload.</param>
    /// <param name="cancellationToken">Cancellation before and during metadata reads.</param>
    /// <returns>Whether the count accounts for the remaining payload exactly.</returns>
    public static bool IsChapterIndex(Stream stream, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var data = new BorrowedBinaryReader(stream, cancellationToken);
        var origin = stream.Position;
        try { return IsChapterIndex(data); }
        finally { stream.Position = origin; }
    }

    /// <summary>Validates a chapter using only its count and captured source extent.</summary>
    /// <param name="data">The bounded metadata reader.</param>
    /// <returns>Whether the count and exact payload extent match a supported chapter.</returns>
    private static bool IsChapterIndex(BorrowedBinaryReader data)
    {
        if (data.Length < 2)
        {
            return false;
        }

        Span<byte> header = stackalloc byte[sizeof(ushort)];
        data.Read(0, header);
        var count = LittleEndian.U16(header, 0);
        return count <= MaxPlausibleScenes && 2 + count * EntryLength == data.Length;
    }

    /// <summary>Reads a chapter index.</summary>
    /// <exception cref="InvalidDataException">The count does not account for the file exactly.</exception>
    public static ChapterIndex Parse(ReadOnlySpan<byte> data, string name = "chapter")
        => Parse(new BorrowedBinaryReader(data), name);

    /// <summary>Reads chapter entries with a fixed metadata buffer, retaining only decoded paths and flags.</summary>
    /// <param name="stream">A borrowed readable, seekable payload whose position is restored on every exit.</param>
    /// <param name="name">The existing diagnostic name.</param>
    /// <param name="cancellationToken">Cancellation between entries and partial reads.</param>
    /// <returns>The complete owned chapter metadata.</returns>
    /// <exception cref="InvalidDataException">The count does not account for the payload exactly.</exception>
    public static ChapterIndex Parse(Stream stream, string name = "chapter", CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var data = new BorrowedBinaryReader(stream, cancellationToken);
        var origin = stream.Position;
        try { return Parse(data, name); }
        finally { stream.Position = origin; }
    }

    /// <summary>Uses the same chapter layout for borrowed spans and seekable payloads.</summary>
    /// <param name="data">The payload-relative metadata reader.</param>
    /// <param name="name">The diagnostic name retained by the chapter.</param>
    /// <returns>Decoded paths and flags in source order.</returns>
    private static ChapterIndex Parse(BorrowedBinaryReader data, string name)
    {
        Span<byte> header = stackalloc byte[sizeof(ushort)];
        if (data.Length >= header.Length) data.Read(0, header);
        var count = data.Length >= header.Length ? LittleEndian.U16(header, 0) : 0;
        if (!IsChapterIndex(data))
        {
            throw new InvalidDataException(
                $"'{name}': declares {EnglishCount.Of(count, "scene", "scenes")}, which needs {2 + count * EntryLength} " +
                $"bytes, but the file is {data.Length}.");
        }

        var scenes = new List<ChapterScene>(count);
        Span<byte> record = stackalloc byte[EntryLength];

        for (var i = 0; i < count; i++)
        {
            data.Read(2 + i * EntryLength, record);
            var flagged = LittleEndian.U16(record, 0) == 1;
            var path = ReadPath(record[2..]);

            scenes.Add(new ChapterScene
            {
                Path = path.TrimStart(StartMarker),
                IsStart = flagged || path.StartsWith(StartMarker)
            });
        }

        return new ChapterIndex(name, scenes);
    }

    private static string ReadPath(ReadOnlySpan<byte> slot)
    {
        var end = slot.IndexOf((byte)0);
        return Windows1252.GetString(end < 0 ? slot : slot[..end]);
    }
}
