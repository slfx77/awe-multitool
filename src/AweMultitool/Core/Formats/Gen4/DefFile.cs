using AweMultitool.Core.BinaryIO;

namespace AweMultitool.Core.Formats.Gen4;

/// <summary>
///     A generation-4 <c>.def</c> file — the plain <c>key=value</c> text that describes an entity class.
/// </summary>
/// <remarks>
///     Keys are matched without regard to case, and a repeated key resolves <b>last-wins</b>. This is a
///     deliberate divergence from <c>GamObject</c>'s first-wins <c>TryAdd</c>, and it is load-bearing:
///     <c>DEF/menu/button1.def</c> writes <c>Condition1=rollover</c> and then <c>Condition1=click</c>, so
///     a first-wins reader produces a button that cannot be clicked. Forty-two keys repeat across
///     thirty-eight of the files.
/// </remarks>
public sealed class DefFile
{
    private DefFile(string name, IReadOnlyList<Gen4Property> entries, IReadOnlyDictionary<string, string> resolved)
    {
        Name = name;
        Entries = entries;
        Resolved = resolved;
    }

    public string Name { get; }

    /// <summary>Every <c>key=value</c> line in the order written, duplicates kept.</summary>
    public IReadOnlyList<Gen4Property> Entries { get; }

    /// <summary>The keys resolved last-wins, keyed without regard to case.</summary>
    public IReadOnlyDictionary<string, string> Resolved { get; }

    /// <summary>The value for a key, matched without regard to case, or null when absent.</summary>
    public string? Value(string key)
    {
        return Resolved.TryGetValue(key, out var value) ? value : null;
    }

    /// <summary>Reads a <c>.def</c> file from its bytes.</summary>
    public static DefFile Parse(byte[] data, string name)
    {
        ArgumentNullException.ThrowIfNull(data);
        return ParseText(Windows1252.GetString(data), name);
    }

    /// <summary>Reads a <c>.def</c> file from already-decoded text.</summary>
    public static DefFile ParseText(string text, string name)
    {
        ArgumentNullException.ThrowIfNull(text);

        var entries = new List<Gen4Property>();
        var resolved = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim('\r', ' ', '\t');
            if (line.Length == 0)
            {
                continue;
            }

            var split = line.IndexOf('=', StringComparison.Ordinal);
            if (split < 0)
            {
                continue;
            }

            var key = line[..split].Trim();
            var value = line[(split + 1)..].Trim();
            entries.Add(new Gen4Property(key, value));
            resolved[key] = value; // last assignment wins
        }

        return new DefFile(name, entries, resolved);
    }

    /// <summary>
    ///     Whether decoded text looks like a <c>.def</c> — at least one line, and every non-blank line
    ///     carries an <c>=</c>.
    /// </summary>
    public static bool IsDefText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var any = false;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim('\r', ' ', '\t');
            if (line.Length == 0)
            {
                continue;
            }

            if (!line.Contains('=', StringComparison.Ordinal))
            {
                return false;
            }

            any = true;
        }

        return any;
    }
}