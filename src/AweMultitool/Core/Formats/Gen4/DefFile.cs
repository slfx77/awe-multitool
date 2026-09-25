using AweMultitool.Core.BinaryIO;
using Slfx77.Multitool.Core.IO;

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
    /// <summary>Retains the parsed source order and its last-assignment lookup.</summary>
    /// <param name="name">The caller-supplied source name.</param>
    /// <param name="entries">Every retained property in source order.</param>
    /// <param name="resolved">Case-insensitive last-assignment values.</param>
    private DefFile(string name, IReadOnlyList<Gen4Property> entries, IReadOnlyDictionary<string, string> resolved)
    {
        Name = name;
        Entries = entries;
        Resolved = resolved;
    }

    /// <summary>The caller-supplied source name.</summary>
    public string Name { get; }

    /// <summary>Every <c>key=value</c> line in the order written, duplicates kept.</summary>
    public IReadOnlyList<Gen4Property> Entries { get; }

    /// <summary>The keys resolved last-wins, keyed without regard to case.</summary>
    public IReadOnlyDictionary<string, string> Resolved { get; }

    /// <summary>The value for a key, matched without regard to case, or null when absent.</summary>
    /// <param name="key">The property key to resolve.</param>
    /// <returns>The last assigned value, or null when the key is absent.</returns>
    public string? Value(string key)
    {
        return Resolved.TryGetValue(key, out var value) ? value : null;
    }

    /// <summary>Reads a <c>.def</c> file from its bytes.</summary>
    /// <param name="data">The complete Windows-1252 source bytes.</param>
    /// <param name="name">The caller-supplied source name.</param>
    /// <returns>The retained property rows and case-insensitive last-assignment lookup.</returns>
    public static DefFile Parse(byte[] data, string name)
    {
        ArgumentNullException.ThrowIfNull(data);
        using var input = new MemoryStream(data, writable: false);
        return Parse(input, name);
    }

    /// <summary>Reads Windows-1252 definition lines from a borrowed stream without a whole-file text buffer.</summary>
    /// <param name="data">A readable stream at the first source byte; seeking is not required and the stream stays open.</param>
    /// <param name="name">The caller-supplied source name.</param>
    /// <param name="cancellationToken">Cancels line reads and property parsing before a result is returned.</param>
    /// <returns>The retained property rows and case-insensitive last-assignment lookup.</returns>
    /// <exception cref="ArgumentNullException">The input stream is null.</exception>
    /// <exception cref="OperationCanceledException">Cancellation prevents publication of a parsed definition.</exception>
    /// <remarks>Only LF separates lines. Working memory is proportional to retained parsed rows plus the longest line.
    /// Stream read failures propagate; cancellation and failure never dispose the borrowed stream.</remarks>
    public static DefFile Parse(Stream data, string name, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(data);
        return ParseLines(ByteLineReader.ReadLines(data, cancellationToken)
            .Select(static line => Windows1252.GetString(line)), name, cancellationToken);
    }

    /// <summary>Reads a <c>.def</c> file from already-decoded text.</summary>
    /// <param name="text">Decoded source text whose LF characters separate lines.</param>
    /// <param name="name">The caller-supplied source name.</param>
    /// <returns>The retained property rows and case-insensitive last-assignment lookup.</returns>
    public static DefFile ParseText(string text, string name)
    {
        ArgumentNullException.ThrowIfNull(text);

        return ParseLines(Gen4TextLines.Enumerate(text), name, CancellationToken.None);
    }

    /// <summary>Parses one decoded line at a time while retaining duplicate rows and their original ordering.</summary>
    /// <param name="lines">Decoded LF-separated lines, including any retained CR characters.</param>
    /// <param name="name">The caller-supplied source name.</param>
    /// <param name="token">Cancels parsing before the completed result is returned.</param>
    /// <returns>The complete parsed definition.</returns>
    private static DefFile ParseLines(IEnumerable<string> lines, string name, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var entries = new List<Gen4Property>();
        var resolved = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in lines)
        {
            token.ThrowIfCancellationRequested();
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

        token.ThrowIfCancellationRequested();
        return new DefFile(name, entries, resolved);
    }

    /// <summary>
    ///     Whether decoded text looks like a <c>.def</c> — at least one line, and every non-blank line
    ///     carries an <c>=</c>.
    /// </summary>
    /// <param name="text">Decoded source text to classify without building a parsed definition.</param>
    /// <returns>True when at least one nonblank line exists and every such line contains an equals sign.</returns>
    public static bool IsDefText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var any = false;
        foreach (var raw in Gen4TextLines.Enumerate(text))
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
