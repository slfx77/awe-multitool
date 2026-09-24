// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Tests.Core.Formats.Omt;

/// <summary>Forces short metadata reads and rejects any attempt to read unrelated OMT payload bytes.</summary>
internal sealed class OmtStrictMetadataStream : MemoryStream
{
    internal const int Origin = 11;
    private readonly CancellationTokenSource? _cancelAfterRead;

    /// <summary>Wraps the complete independent container behind an unrelated prefix.</summary>
    internal OmtStrictMetadataStream(byte[] container, CancellationTokenSource? cancelAfterRead = null)
        : base(Prefix(container), writable: false)
    {
        Position = Origin;
        _cancelAfterRead = cancelAfterRead;
    }

    /// <summary>The actual bytes delivered to the directory parser.</summary>
    internal int BytesRead { get; private set; }

    /// <summary>Delivers at most three metadata bytes and optionally cancels the next parser read.</summary>
    public override int Read(Span<byte> buffer)
    {
        if (Position < Origin + OmtStrictDirectoryTests.DirectoryOffset && Position + buffer.Length > Origin + 8)
            throw new InvalidOperationException("The source reader attempted to read a chunk payload.");
        var count = base.Read(buffer[..Math.Min(3, buffer.Length)]);
        BytesRead += count;
        _cancelAfterRead?.Cancel();
        return count;
    }

    /// <summary>Copies fixture bytes once while keeping their container-relative offsets unchanged.</summary>
    private static byte[] Prefix(byte[] container)
    {
        var result = new byte[Origin + container.Length];
        container.CopyTo(result, Origin);
        return result;
    }
}
