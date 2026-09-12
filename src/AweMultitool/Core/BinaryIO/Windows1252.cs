namespace AweMultitool.Core.BinaryIO;

/// <summary>
///     Decodes bytes as Windows-1252, the code page AWE's script and dialogue text is written in.
/// </summary>
/// <remarks>
///     <para>
///         <b>This is a deliberate exception to the repository's <c>Encoding.Latin1</c> convention</b>, and
///         the evidence for it is specific. Across the 14,419 decoded lines in the five games that ship
///         script tables, 650 bytes fall in the <c>0x80</c>–<c>0x9F</c> range: 330 of <c>0x92</c>, 319 of
///         <c>0x85</c> and one <c>0x96</c>. In Windows-1252 those are a curly apostrophe, an ellipsis and an
///         en dash — <c>I don't want this!</c>, <c>Ok… Could you tell me</c>, <c>uhhh – loser-riffic</c>. In
///         Latin-1 they are invisible C1 control characters, so Latin-1 does not merely render them
///         differently, it silently destroys them while every line count stays right.
///     </para>
///     <para>
///         Only <c>0x80</c>–<c>0x9F</c> differs between the two; <c>0xA0</c>–<c>0xFF</c> is identical. So
///         this is a 32-entry override rather than a code page. The alternative —
///         <c>System.Text.Encoding.CodePages</c> plus a process-wide <c>CodePagesEncodingProvider</c>
///         registration — is a package reference and a startup side effect, on a CLI published trimmed, to
///         obtain thirty-two characters.
///     </para>
/// </remarks>
internal static class Windows1252
{
    /// <summary>The longest line in the corpus is 368 bytes, so a script line never leaves the stack.</summary>
    private const int StackLimit = 1024;

    /// <summary>
    ///     What each byte from <c>0x80</c> to <c>0x9F</c> means.
    /// </summary>
    /// <remarks>
    ///     Written as escapes rather than literals so the table survives any re-encoding of this file,
    ///     and so the five code points Windows-1252 leaves undefined — <c>0x81</c>, <c>0x8D</c>,
    ///     <c>0x8F</c>, <c>0x90</c>, <c>0x9D</c> — are visibly deliberate. Those keep their raw value,
    ///     which is what Windows itself does.
    /// </remarks>
    private static readonly char[] HighRange =
    [
        '\u20AC', '\u0081', '\u201A', '\u0192', '\u201E', '\u2026', '\u2020', '\u2021',
        '\u02C6', '\u2030', '\u0160', '\u2039', '\u0152', '\u008D', '\u017D', '\u008F',
        '\u0090', '\u2018', '\u2019', '\u201C', '\u201D', '\u2022', '\u2013', '\u2014',
        '\u02DC', '\u2122', '\u0161', '\u203A', '\u0153', '\u009D', '\u017E', '\u0178'
    ];

    /// <summary>Decodes <paramref name="data" /> as Windows-1252.</summary>
    public static string GetString(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
        {
            return "";
        }

        var chars = data.Length <= StackLimit
            ? stackalloc char[data.Length]
            : new char[data.Length];

        for (var i = 0; i < data.Length; i++)
        {
            var value = data[i];
            chars[i] = value is >= 0x80 and <= 0x9F ? HighRange[value - 0x80] : (char)value;
        }

        return new string(chars);
    }
}