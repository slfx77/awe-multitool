// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Tests.Core.Operations;

/// <summary>Records exactly one retirement of a fixture stream while retaining ordinary seekable memory behavior.</summary>
internal sealed class ArchiveModelTestStream : MemoryStream
{
    private Action? _retired;

    /// <summary>Borrows immutable fixture bytes and records the owner's stream-count callback.</summary>
    /// <param name="bytes">Fixture payload, not copied or mutated.</param>
    /// <param name="retired">Callback invoked once after the stream is disposed.</param>
    internal ArchiveModelTestStream(byte[] bytes, Action retired) : base(bytes, writable: false) => _retired = retired;

    /// <summary>Closes the stream and decrements its owner's count once, including asynchronous disposal.</summary>
    /// <param name="disposing">Whether managed stream state is being retired.</param>
    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) Interlocked.Exchange(ref _retired, null)?.Invoke();
    }
}
