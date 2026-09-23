using Slfx77.Multitool.Core.IO;

namespace AweMultitool.Core.Formats.Scene;

/// <summary>A parsed scene file.</summary>
public sealed class SceneDocument : IDisposable, IAsyncDisposable
{
    /// <summary>The retained file owner, or null when records borrow already materialized caller bytes.</summary>
    internal RetainedReadOnlySource? SourceOwner { get; init; }

    /// <summary>The name this scene was parsed under, for error messages.</summary>
    public required string Name { get; init; }

    public required SceneGeneration Generation { get; init; }

    /// <summary>
    ///     The path the file writes for itself, e.g. <c>Scenes\SBHouse\SBSink.sb4</c>. Generation 2
    ///     writes no such thing, so it is empty there.
    /// </summary>
    public required string SelfPath { get; init; }

    /// <summary>Every record read, in file order.</summary>
    public required IReadOnlyList<SceneRecord> Records { get; init; }

    /// <summary>
    ///     Whether a generation-3 file carried its mandatory terminal <c>DONE</c>. Generation 2 has no
    ///     terminator and therefore reports <see langword="false" /> here without being incomplete.
    /// </summary>
    public required bool HasTerminator { get; init; }

    /// <summary>
    ///     Bytes consumed by the preamble, records and recognized terminal framing. Equal to the file
    ///     length for a scene that read cleanly, and the format's only integrity check — see the remarks
    ///     on <see cref="SceneFile" />.
    /// </summary>
    public required int BytesConsumed { get; init; }

    /// <summary>The file's length, so a caller can weigh <see cref="BytesConsumed" /> against it.</summary>
    public required int Length { get; init; }

    /// <summary>Whether the record stream and its generation-specific framing are both complete.</summary>
    public bool IsComplete => BytesConsumed == Length &&
                              (Generation == SceneGeneration.Generation2 || HasTerminator);

    /// <summary>Every record carrying one class code.</summary>
    /// <param name="code">The exact engine class code to select.</param>
    /// <returns>The original matching records in file order.</returns>
    public IEnumerable<SceneRecord> OfCode(string code)
    {
        return Records.Where(record => string.Equals(record.Code, code, StringComparison.Ordinal));
    }

    /// <summary>Rejects new file cursors and releases the source after admitted readers close; memory documents are unchanged.</summary>
    public void Dispose() => SourceOwner?.Dispose();

    /// <summary>Rejects new file cursors and awaits admitted readers and handle release; memory documents complete immediately.</summary>
    /// <returns>The retained source's retirement completion, also after an earlier synchronous disposal.</returns>
    public ValueTask DisposeAsync() => SourceOwner?.DisposeAsync() ?? ValueTask.CompletedTask;
}
