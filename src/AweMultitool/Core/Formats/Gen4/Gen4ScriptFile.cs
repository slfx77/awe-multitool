using System.Collections.Frozen;
using AweMultitool.Core.BinaryIO;

namespace AweMultitool.Core.Formats.Gen4;

/// <summary>One line of a generation-4 script.</summary>
public sealed record Gen4ScriptLine(string Raw, string? Verb, IReadOnlyList<string> Tokens, bool IsLabel);

/// <summary>
/// A generation-4 <c>.txt</c> script — a different language from the generation 2/3 tables, so it
/// keeps its own reader.
/// </summary>
/// <remarks>
/// Lines are whitespace-separated, one command each, with a verb as the head token; a <c>*</c>-prefixed
/// line is a label. The corpus's 260 <c>.txt</c> split 250 scripts / 7 prose / 3 empty, and the split
/// hinges on the verb vocabulary: the well-known handful (<c>if</c>, <c>set</c>, <c>loadlevel</c>…) are
/// only examples, and pinning just those demotes real scripts full of one-off commands like
/// <c>setmission</c> or <c>fireprojectile</c> to prose. The full set of 73 is <see cref="Verbs"/>.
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
        "translucent", "unequip", "unpauseallsounds", "var", "wait", "watch", "zoomto",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly char[] Whitespace = [' ', '\t'];

    private Gen4ScriptFile(string name, IReadOnlyList<Gen4ScriptLine> lines)
    {
        Name = name;
        Lines = lines;
    }

    public string Name { get; }

    /// <summary>The command lines, blanks dropped.</summary>
    public IReadOnlyList<Gen4ScriptLine> Lines { get; }

    public bool IsEmpty => Lines.Count == 0;

    /// <summary>Reads a script from its bytes.</summary>
    public static Gen4ScriptFile Parse(byte[] data, string name)
    {
        ArgumentNullException.ThrowIfNull(data);
        return ParseText(Windows1252.GetString(data), name);
    }

    /// <summary>Reads a script from already-decoded text.</summary>
    public static Gen4ScriptFile ParseText(string text, string name)
    {
        ArgumentNullException.ThrowIfNull(text);

        var lines = new List<Gen4ScriptLine>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim('\r');
            if (line.Trim().Length == 0)
            {
                continue;
            }

            var trimmed = line.TrimStart();
            var isLabel = trimmed.StartsWith('*');
            var tokens = trimmed.Split(Whitespace, StringSplitOptions.RemoveEmptyEntries);
            var verb = !isLabel && tokens.Length > 0 ? tokens[0] : null;
            lines.Add(new Gen4ScriptLine(line, verb, tokens, isLabel));
        }

        return new Gen4ScriptFile(name, lines);
    }

    /// <summary>
    /// Whether decoded text is a script rather than prose: every non-blank line is a label or leads
    /// with a known verb. Prose (readme, legal, config, dialogue tables) fails on its first sentence.
    /// </summary>
    public static bool IsScript(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var any = false;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim('\r');
            if (line.Trim().Length == 0)
            {
                continue;
            }

            any = true;
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith('*'))
            {
                continue;
            }

            var tokens = trimmed.Split(Whitespace, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0 || !Verbs.Contains(tokens[0]))
            {
                return false;
            }
        }

        return any;
    }
}
