using AweMultitool.Core.BinaryIO;

namespace AweMultitool.Core.Formats.Script;

/// <summary>
///     Reader for the obfuscated line tables that carry every script and every line of dialogue in the
///     generation-2 and generation-3 games: <c>.sb2</c>, <c>.sb3</c>, <c>.sd2</c> and <c>.sbt</c>.
/// </summary>
/// <remarks>
///     <para>Specification and evidence trail: <c>docs/formats/awe-script-tables.md</c>.</para>
///     <para>
///         The container is a count and a list of length-prefixed lines, each byte exclusive-ORed with
///         <c>0x30</c>. That key maps <c>)</c> to a tab and <c>*</c> to a newline, so the decoded text is
///         tab-separated and newline-terminated. Unlike everything inside an OMT container, the two counts
///         are <b>little-endian</b> — this is the first AWE format written for the PC alone.
///     </para>
///     <para>
///         There is no magic, no version and no checksum, so <see cref="ScriptTable.BytesConsumed" /> is the
///         entire proof that the layout is right: every byte in the file is either one of the two length
///         words or a payload byte counted by one of them, so a wrong line count, a wrong byte count or the
///         wrong byte order all land the cursor somewhere other than the end. Landing exactly on it, for
///         1,133 of the corpus's 1,134 files, leaves nothing over to be wrong about.
///     </para>
///     <para>
///         That same rule is what <see cref="IsScriptTable" /> uses, and it is strong: run over the 13,775
///         files in the five game trees that are <i>not</i> script tables, it accepts none of them. It also
///         separates the two confusing cases without a heuristic — the five legitimate empty tables are
///         exactly two bytes long and consume two, while <c>users.sb3</c> is a save file that shares the
///         extension, declares no lines and still has 2,158 bytes after them.
///     </para>
/// </remarks>
public static class ScriptTableFile
{
    /// <summary>The obfuscation key. A plain exclusive-OR over every payload byte.</summary>
    private const byte Obfuscation = 0x30;

    /// <summary>
    ///     A table declaring more lines than this is taken as not being a table at all. The largest
    ///     real table in the corpus holds 384 lines.
    /// </summary>
    private const int MaxPlausibleLines = 8192;

    /// <summary>
    ///     A line longer than this is taken the same way. The longest real line is 368 bytes.
    /// </summary>
    private const int MaxPlausibleLineBytes = 4096;

    /// <summary>The header row every dialogue table opens with, once decoded.</summary>
    private const string DialogueHeaderPrefix = "Scene\tConver.";

    /// <summary>
    ///     Whether <paramref name="data" /> is a script table, judged by walking its length prefixes and
    ///     requiring them to land exactly on the end.
    /// </summary>
    public static bool IsScriptTable(ReadOnlySpan<byte> data)
    {
        if (data.Length < 2)
        {
            return false;
        }

        var lineCount = LittleEndian.U16(data, 0);
        if (lineCount > MaxPlausibleLines)
        {
            return false;
        }

        var p = 2;
        for (var i = 0; i < lineCount; i++)
        {
            if (!LittleEndian.IsRangeWithin(p, 2, data.Length))
            {
                return false;
            }

            var byteCount = LittleEndian.U16(data, p);
            p += 2;
            if (byteCount > MaxPlausibleLineBytes || !LittleEndian.IsRangeWithin(p, byteCount, data.Length))
            {
                return false;
            }

            p += byteCount;
        }

        return p == data.Length;
    }

    /// <summary>Decodes a script table.</summary>
    /// <exception cref="InvalidDataException">
    ///     The stream does not consume its bytes exactly, which for this format means it is not a script
    ///     table.
    /// </exception>
    public static ScriptTable Parse(ReadOnlySpan<byte> data, string name = "script")
    {
        Require(0, 2, data.Length, name, "line count");

        var lineCount = LittleEndian.U16(data, 0);
        if (lineCount > MaxPlausibleLines)
        {
            throw new InvalidDataException(
                $"'{name}': declares {lineCount} lines, more than any real table " +
                $"(the largest holds 384), so this is not a script table.");
        }

        var p = 2;
        var lines = new List<ScriptLine>(lineCount);

        for (var i = 0; i < lineCount; i++)
        {
            Require(p, 2, data.Length, name, $"length of line {i}");
            var byteCount = LittleEndian.U16(data, p);
            p += 2;

            if (byteCount > MaxPlausibleLineBytes)
            {
                throw new InvalidDataException(
                    $"'{name}': line {i} declares {byteCount} bytes, more than any real line " +
                    $"(the longest is 368).");
            }

            Require(p, byteCount, data.Length, name, $"line {i}");
            lines.Add(ReadLine(data.Slice(p, byteCount), i, byteCount));
            p += byteCount;
        }

        if (p != data.Length)
        {
            throw new InvalidDataException(
                $"'{name}': {lineCount} line(s) consume {p} bytes but the file is {data.Length}. " +
                $"The table has no magic or version, so exact consumption is the only check there " +
                $"is, and this file fails it.");
        }

        return new ScriptTable
        {
            Name = name,
            Lines = lines,
            Kind = ClassifyKind(lines),
            BytesConsumed = p
        };
    }

    /// <summary>Deobfuscates one line and splits it into its tab-separated fields.</summary>
    private static ScriptLine ReadLine(ReadOnlySpan<byte> stored, int index, int byteCount)
    {
        var plain = stored.Length <= 1024 ? stackalloc byte[stored.Length] : new byte[stored.Length];
        for (var i = 0; i < stored.Length; i++)
        {
            plain[i] = (byte)(stored[i] ^ Obfuscation);
        }

        // The newline is a terminator rather than content, so it comes off before the split -
        // otherwise every last field would carry one.
        var endsWithNewLine = plain.Length > 0 && plain[^1] == (byte)'\n';
        var text = Windows1252.GetString(endsWithNewLine ? plain[..^1] : plain);

        return new ScriptLine
        {
            Index = index,
            Text = text,
            Fields = text.Split('\t'),
            ByteCount = byteCount,
            EndsWithNewLine = endsWithNewLine
        };
    }

    /// <summary>
    ///     Reads the content shape off the first line.
    /// </summary>
    /// <remarks>
    ///     One rule, exact on the corpus: a dialogue table names its own columns in row zero and every
    ///     one of the 258 that does starts <c>Scene</c>, tab, <c>Conver.</c>. Nothing else in the corpus
    ///     does. The result is advisory — it never affects parsing and never throws — because the
    ///     classification cannot partition the corpus cleanly: generation 2's 52 dialogue files carry no
    ///     header at all, and generation 3's string tables are indistinguishable from its command
    ///     scripts, both being tab-free plain lines.
    /// </remarks>
    private static ScriptTableKind ClassifyKind(List<ScriptLine> lines)
    {
        return lines.Count > 0 && lines[0].Text.StartsWith(DialogueHeaderPrefix, StringComparison.Ordinal)
            ? ScriptTableKind.Dialogue
            : ScriptTableKind.Script;
    }

    private static void Require(int offset, int length, int available, string name, string what)
    {
        if (!LittleEndian.IsRangeWithin(offset, length, available))
        {
            throw new InvalidDataException(
                $"'{name}': {what} needs {length} bytes at {offset} but the file is {available} bytes.");
        }
    }
}