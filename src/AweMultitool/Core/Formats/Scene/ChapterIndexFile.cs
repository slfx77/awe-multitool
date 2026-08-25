using AweMultitool.Core.BinaryIO;

namespace AweMultitool.Core.Formats.Scene;

/// <summary>One scene listed in a chapter index.</summary>
public sealed class ChapterScene
{
    /// <summary>
    /// The scene's path below the install, e.g. <c>Scenes\SBHouse\SBSink.sb4</c>, with the
    /// start-scene marker removed.
    /// </summary>
    public required string Path { get; init; }

    /// <summary>
    /// Whether this is the chapter's start scene. Marked twice over: a <c>u16</c> flag of 1 and a
    /// <c>*</c> in front of the path, which agree in every entry of every chapter.
    /// </summary>
    public required bool IsStart { get; init; }
}

/// <summary>
/// The chapter index the generation-3 games ship beside their scenes: <c>.loc</c>.
/// </summary>
/// <remarks>
/// <para>
/// A <c>u16</c> count, then that many 258-byte entries of a <c>u16</c> flag and a 256-byte path
/// slot padded with <c>0xCC</c>. The whole file is <c>2 + 258 * count</c> bytes, which holds for
/// all 38 indexes — 12 in <i>The SpongeBob SquarePants Movie</i> and 26 in
/// <i>Lights, Camera, Pants!</i> — and is the only integrity check the format offers.
/// </para>
/// <para>
/// The count really is 16-bit: read as a <c>u32</c> the arithmetic leaves two bytes over on every
/// file.
/// </para>
/// </remarks>
public sealed class ChapterIndex
{
    /// <summary>A flag and a fixed path slot.</summary>
    private const int EntryLength = 2 + 256;

    /// <summary>What a start scene's path is prefixed with, beside its flag.</summary>
    private const char StartMarker = '*';

    /// <summary>
    /// More entries than this means the file is not a chapter index. The longest ships 26.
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
    {
        if (data.Length < 2)
        {
            return false;
        }

        var count = LittleEndian.U16(data, 0);
        return count <= MaxPlausibleScenes && 2 + (count * EntryLength) == data.Length;
    }

    /// <summary>Reads a chapter index.</summary>
    /// <exception cref="InvalidDataException">The count does not account for the file exactly.</exception>
    public static ChapterIndex Parse(ReadOnlySpan<byte> data, string name = "chapter")
    {
        if (!IsChapterIndex(data))
        {
            var declared = data.Length >= 2 ? LittleEndian.U16(data, 0) : 0;
            throw new InvalidDataException(
                $"'{name}': declares {declared} scene(s), which needs {2 + (declared * EntryLength)} " +
                $"bytes, but the file is {data.Length}.");
        }

        var count = LittleEndian.U16(data, 0);
        var scenes = new List<ChapterScene>(count);

        for (var i = 0; i < count; i++)
        {
            var entry = 2 + (i * EntryLength);
            var flagged = LittleEndian.U16(data, entry) == 1;
            var path = ReadPath(data.Slice(entry + 2, 256));

            scenes.Add(new ChapterScene
            {
                Path = path.TrimStart(StartMarker),
                IsStart = flagged || path.StartsWith(StartMarker),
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
