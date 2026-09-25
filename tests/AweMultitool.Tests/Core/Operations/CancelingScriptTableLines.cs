using System.Collections;
using AweMultitool.Core.Formats.Script;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Places cancellation between two real serialized rows without timing races or a large fixture.</summary>
internal sealed class CancelingScriptTableLines : IReadOnlyList<ScriptLine>
{
    private readonly IReadOnlyList<ScriptLine> _lines;
    private readonly CancellationTokenSource _cancellation;

    /// <summary>Borrows a tiny decoded row sequence and the test's cancellation owner.</summary>
    /// <param name="lines">Rows yielded in order until production serialization observes cancellation.</param>
    /// <param name="cancellation">Canceled immediately after the first row has finished serialization.</param>
    public CancelingScriptTableLines(IReadOnlyList<ScriptLine> lines, CancellationTokenSource cancellation)
    {
        _lines = lines;
        _cancellation = cancellation;
    }

    /// <summary>The number of rows whose consumer advanced to the next enumeration step.</summary>
    public int CompletedRows { get; private set; }

    /// <summary>The number of borrowed fixture rows.</summary>
    public int Count => _lines.Count;

    /// <summary>Returns the borrowed row without triggering enumeration cancellation.</summary>
    /// <param name="index">The zero-based fixture row.</param>
    /// <returns>The exact decoded line.</returns>
    public ScriptLine this[int index] => _lines[index];

    /// <summary>Yields a row, then cancels only after its serializer requests the next one.</summary>
    /// <returns>The instrumented enumeration; no asynchronous task or output observer is needed.</returns>
    public IEnumerator<ScriptLine> GetEnumerator()
    {
        foreach (var line in _lines)
        {
            yield return line;
            CompletedRows++;
            if (CompletedRows == 1) _cancellation.Cancel();
        }
    }

    /// <summary>Delegates untyped enumeration to the same deterministic cancellation sequence.</summary>
    /// <returns>The instrumented typed enumerator.</returns>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
