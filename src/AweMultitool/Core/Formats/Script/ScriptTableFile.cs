using System.Security.Cryptography;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Localization;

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
        ValidateLineCount(lineCount, name);

        var p = 2;
        var lines = new List<ScriptLine>(lineCount);

        for (var i = 0; i < lineCount; i++)
        {
            Require(p, 2, data.Length, name, $"length of line {i}");
            var byteCount = LittleEndian.U16(data, p);
            p += 2;

            ValidateLineByteCount(byteCount, i, name);

            Require(p, byteCount, data.Length, name, $"line {i}");
            lines.Add(ReadLine(data.Slice(p, byteCount), i, byteCount));
            p += byteCount;
        }

        if (p != data.Length)
        {
            throw new InvalidDataException(
                $"'{name}': {EnglishCount.Of(lineCount, "line consumes", "lines consume")} {p} bytes but the file is {data.Length}. " +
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

    /// <summary>Decodes and hashes one borrowed table stream in a single pass with a bounded line buffer.</summary>
    /// <param name="source">A readable stream positioned at the table's first byte; seeking and length access are not required.</param>
    /// <param name="name">The original filename retained by the table and included in malformed-input errors.</param>
    /// <param name="cancellationToken">Cancellation observed between reads, decoded lines and result publication.</param>
    /// <returns>The fully decoded table and lowercase SHA-256 of its original encoded bytes.</returns>
    /// <exception cref="ArgumentNullException">The source is null.</exception>
    /// <exception cref="InvalidDataException">Counts are implausible, a line is truncated or data remains after the declared lines.</exception>
    /// <exception cref="OperationCanceledException">The source lifetime is canceled before the complete result is returned.</exception>
    /// <remarks>The source remains open and advances through the consumed input. Reads request at most 4096 bytes;
    /// only the decoded table is retained, and trailing input is rejected by an explicit end-of-stream read.</remarks>
    public static ScriptTableReadResult ReadWithHash(Stream source, string name = "script",
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> buffer = stackalloc byte[MaxPlausibleLineBytes];
        ReadHashed(source, buffer[..2], hash, 0, name, "line count", cancellationToken);
        var lineCount = LittleEndian.U16(buffer, 0);
        ValidateLineCount(lineCount, name);
        var position = 2;
        var lines = new List<ScriptLine>(lineCount);
        for (var index = 0; index < lineCount; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReadHashed(source, buffer[..2], hash, position, name, $"length of line {index}", cancellationToken);
            var byteCount = LittleEndian.U16(buffer, 0);
            position += 2;
            ValidateLineByteCount(byteCount, index, name);
            ReadHashed(source, buffer[..byteCount], hash, position, name, $"line {index}", cancellationToken);
            lines.Add(ReadLine(buffer[..byteCount], index, byteCount));
            position += byteCount;
        }

        cancellationToken.ThrowIfCancellationRequested();
        var trailing = source.Read(buffer[..1]);
        cancellationToken.ThrowIfCancellationRequested();
        if (trailing != 0)
        {
            throw new InvalidDataException(
                $"'{name}': {EnglishCount.Of(lineCount, "line consumes", "lines consume")} {position} bytes but the stream has trailing data. " +
                "The table has no magic or version, so exact consumption is the only check there " +
                "is, and this file fails it.");
        }

        var table = new ScriptTable
        {
            Name = name,
            Lines = lines,
            Kind = ClassifyKind(lines),
            BytesConsumed = position
        };
        var sha256 = Convert.ToHexStringLower(hash.GetHashAndReset());
        cancellationToken.ThrowIfCancellationRequested();
        return new ScriptTableReadResult(table, sha256);
    }

    /// <summary>Fills one prefix or bounded line while hashing exactly the original bytes returned by each read.</summary>
    /// <param name="source">The borrowed source at the next unread byte.</param>
    /// <param name="destination">A prefix or line buffer no larger than the accepted line limit.</param>
    /// <param name="hash">The fingerprint accumulating original encoded bytes.</param>
    /// <param name="offset">The expected byte position relative to the table's start.</param>
    /// <param name="name">The source name used for malformed-input errors.</param>
    /// <param name="what">The prefix or line being read.</param>
    /// <param name="cancellationToken">Cancellation checked around each possibly partial read.</param>
    /// <exception cref="InvalidDataException">The stream ends before the requested prefix or line is complete.</exception>
    private static void ReadHashed(Stream source, Span<byte> destination, IncrementalHash hash, int offset,
        string name, string what, CancellationToken cancellationToken)
    {
        var filled = 0;
        while (filled < destination.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var count = source.Read(destination[filled..]);
            cancellationToken.ThrowIfCancellationRequested();
            if (count == 0)
            {
                throw new InvalidDataException(
                    $"'{name}': {what} needs {destination.Length} bytes at {offset} but the file is {offset + filled} bytes.");
            }
            hash.AppendData(destination.Slice(filled, count));
            filled += count;
        }
    }

    /// <summary>Applies the same authored-line plausibility limit to span and stream readers.</summary>
    /// <param name="lineCount">The declared unsigned line count.</param>
    /// <param name="name">The source name included in a rejection.</param>
    /// <exception cref="InvalidDataException">The count exceeds the established table limit.</exception>
    private static void ValidateLineCount(int lineCount, string name)
    {
        if (lineCount > MaxPlausibleLines)
        {
            throw new InvalidDataException(
                $"'{name}': declares {lineCount} lines, more than any real table " +
                $"(the largest holds 384), so this is not a script table.");
        }
    }

    /// <summary>Applies the same bounded line-size check before either reader allocates or decodes its payload.</summary>
    /// <param name="byteCount">The declared encoded line size.</param>
    /// <param name="index">The original zero-based line index.</param>
    /// <param name="name">The source name included in a rejection.</param>
    /// <exception cref="InvalidDataException">The encoded line exceeds the established size limit.</exception>
    private static void ValidateLineByteCount(int byteCount, int index, string name)
    {
        if (byteCount > MaxPlausibleLineBytes)
        {
            throw new InvalidDataException(
                $"'{name}': line {index} declares {byteCount} bytes, more than any real line " +
                $"(the longest is 368).");
        }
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
