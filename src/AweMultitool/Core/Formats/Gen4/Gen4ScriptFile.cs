using System.Collections.Frozen;
using AweMultitool.Core.BinaryIO;
using Slfx77.Multitool.Core.IO;

namespace AweMultitool.Core.Formats.Gen4;

/// <summary>
///     A generation-4 <c>.txt</c> script — a different language from the generation 2/3 tables, so it
///     keeps its own reader.
/// </summary>
/// <remarks>
///     Lines are whitespace-separated, one command each, with a verb as the head token; a <c>*</c>-prefixed
///     line is a label. The corpus's 260 <c>.txt</c> split 250 scripts / 7 prose / 3 empty, and the split
///     hinges on the verb vocabulary: the well-known handful (<c>if</c>, <c>set</c>, <c>loadlevel</c>…) are
///     only examples, and pinning just those demotes real scripts full of one-off commands like
///     <c>setmission</c> or <c>fireprojectile</c> to prose. The full set of 73 is <see cref="Verbs" />.
/// </remarks>
public sealed class Gen4ScriptFile
{
    /// <summary>The 73 command verbs the corpus uses, matched without regard to case.</summary>
    public static readonly FrozenSet<string> Verbs = new[]
    {
        "activate", "addcurrhitpoints", "addinventory", "bonuspoints", "canceltalk",
        "cleargamestates", "clearwatchvars", "cursor", "displayinventory", "enable", "equip",
        "fadein", "fadeout", "fireprojectile", "fixcamera", "gameactive", "getobjvar", "grab",
        "has", "hide", "if", "loadhud", "loadlevel", "lockcameratoobj", "lockto", "menuactive",
        "moveto", "numequipped", "pause", "pauseallsounds", "pausescripttimers", "pausetalk",
        "playanim", "playbink", "playsound", "print", "removeinventory", "removenonperm", "runtopos",
        "saveplayer", "savevarlist", "script", "set", "setallobjvar", "setcameratoobj",
        "setcollisiongrid", "setgpl", "setloadscreen", "setmeter", "setmission", "setobjvar",
        "setopl", "setpermanent", "setposition", "setpositionobj", "setui", "show", "showstats",
        "spawnatobj", "stopallsounds", "stopplayer", "stoptalk", "tag", "talk", "talkcolor", "timer",
        "translucent", "unequip", "unpauseallsounds", "var", "wait", "watch", "zoomto"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly char[] Whitespace = [' ', '\t'];

    /// <summary>Retains parsed lines and the classification established during the same pass.</summary>
    /// <param name="name">The caller-supplied source name.</param>
    /// <param name="lines">Nonblank lines in source order.</param>
    /// <param name="recognized">Whether the nonempty source contains only labels and recognized verbs.</param>
    private Gen4ScriptFile(string name, IReadOnlyList<Gen4ScriptLine> lines, bool recognized)
    {
        Name = name;
        Lines = lines;
        IsRecognizedScript = recognized;
    }

    /// <summary>The caller-supplied source name.</summary>
    public string Name { get; }

    /// <summary>The command lines, blanks dropped.</summary>
    public IReadOnlyList<Gen4ScriptLine> Lines { get; }

    /// <summary>Whether parsing retained no nonblank lines.</summary>
    public bool IsEmpty => Lines.Count == 0;

    /// <summary>Whether the source is nonempty and every retained line is a label or begins with a recognized verb.</summary>
    public bool IsRecognizedScript { get; }

    /// <summary>Reads a script from its bytes.</summary>
    /// <param name="data">Complete Windows-1252 source bytes.</param>
    /// <param name="name">The caller-supplied source name.</param>
    /// <returns>Retained source lines, parsed tokens and their recognized-script classification.</returns>
    public static Gen4ScriptFile Parse(byte[] data, string name)
    {
        ArgumentNullException.ThrowIfNull(data);
        using var input = new MemoryStream(data, writable: false);
        return Parse(input, name);
    }

    /// <summary>Reads Windows-1252 script lines from a borrowed stream without a whole-file text buffer.</summary>
    /// <param name="data">A readable stream at the first source byte; seeking is not required and the stream stays open.</param>
    /// <param name="name">The caller-supplied source name.</param>
    /// <param name="cancellationToken">Cancels line reads and parsing before a result is returned.</param>
    /// <returns>Retained source lines, parsed tokens and their recognized-script classification.</returns>
    /// <exception cref="ArgumentNullException">The input stream is null.</exception>
    /// <exception cref="OperationCanceledException">Cancellation prevents publication of a parsed script.</exception>
    /// <remarks>Only LF separates lines. Memory is proportional to retained raw lines and tokens plus the longest line.
    /// Stream read failures propagate; cancellation and failure never dispose the borrowed stream.</remarks>
    public static Gen4ScriptFile Parse(Stream data, string name, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(data);
        return ParseLines(ByteLineReader.ReadLines(data, cancellationToken)
            .Select(static line => Windows1252.GetString(line)), name, cancellationToken);
    }

    /// <summary>Reads a script from already-decoded text.</summary>
    /// <param name="text">Decoded text whose LF characters separate lines.</param>
    /// <param name="name">The caller-supplied source name.</param>
    /// <returns>Retained source lines, parsed tokens and their recognized-script classification.</returns>
    public static Gen4ScriptFile ParseText(string text, string name)
    {
        ArgumentNullException.ThrowIfNull(text);

        return ParseLines(Gen4TextLines.Enumerate(text), name, CancellationToken.None);
    }

    /// <summary>Parses and classifies each line once, preserving raw text and all existing whitespace rules.</summary>
    /// <param name="source">Decoded LF-separated source lines.</param>
    /// <param name="name">The caller-supplied source name.</param>
    /// <param name="token">Cancels parsing before the completed result is returned.</param>
    /// <returns>The complete script or prose document and its classification.</returns>
    private static Gen4ScriptFile ParseLines(IEnumerable<string> source, string name, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var lines = new List<Gen4ScriptLine>();
        var recognized = true;
        foreach (var raw in source)
        {
            token.ThrowIfCancellationRequested();
            var line = ParseLine(raw);
            if (line is null) continue;
            lines.Add(line);
            recognized &= IsRecognizedLine(line);
        }

        token.ThrowIfCancellationRequested();
        return new Gen4ScriptFile(name, lines, recognized && lines.Count != 0);
    }

    /// <summary>
    ///     Whether decoded text is a script rather than prose: every non-blank line is a label or leads
    ///     with a known verb. Prose (readme, legal, config, dialogue tables) fails on its first sentence.
    /// </summary>
    /// <param name="text">Decoded text to classify using the same rules as the parsed script.</param>
    /// <returns>True for a nonempty recognized script; false for prose or an empty source.</returns>
    public static bool IsScript(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var any = false;
        foreach (var raw in Gen4TextLines.Enumerate(text))
        {
            var line = ParseLine(raw);
            if (line is null) continue;
            any = true;
            if (!IsRecognizedLine(line)) return false;
        }

        return any;
    }

    /// <summary>Parses one nonblank line without treating internal CR or non-space whitespace as token separators.</summary>
    /// <param name="raw">One LF-separated decoded source line.</param>
    /// <returns>The retained raw line and tokens, or null when the line is entirely whitespace.</returns>
    private static Gen4ScriptLine? ParseLine(string raw)
    {
        var line = raw.Trim('\r');
        if (line.Trim().Length == 0) return null;
        var trimmed = line.TrimStart();
        var isLabel = trimmed.StartsWith('*');
        var tokens = trimmed.Split(Whitespace, StringSplitOptions.RemoveEmptyEntries);
        var verb = !isLabel && tokens.Length > 0 ? tokens[0] : null;
        return new Gen4ScriptLine(line, verb, tokens, isLabel);
    }

    /// <summary>Applies the existing label and case-insensitive verb policy to an already parsed line.</summary>
    /// <param name="line">A nonblank parsed source line.</param>
    /// <returns>True for a label or a recognized head verb.</returns>
    private static bool IsRecognizedLine(Gen4ScriptLine line) => line.IsLabel || line.Verb is { } verb && Verbs.Contains(verb);
}
