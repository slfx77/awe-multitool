using AweMultitool.Core.BinaryIO;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Accounts for the managed animation graph as each source occurrence is materialized.</summary>
internal sealed class Gr2AnimationReadBudget
{
    private readonly long _maximumBytes;
    private readonly CancellationToken _token;
    private long _remaining;

    internal Gr2AnimationReadBudget(long maximumBytes, CancellationToken token)
    {
        _maximumBytes = maximumBytes;
        _remaining = maximumBytes;
        _token = token;
    }

    /// <summary>Checks cancellation between objects and chunks of a large float array.</summary>
    internal void CheckCancellation() => _token.ThrowIfCancellationRequested();

    /// <summary>Charges each reference slot and its clip, group, or track with its fixed-size metadata.</summary>
    internal void ReserveObjects(int count)
    {
        // A group includes its two placement representations and its root motion metadata.
        // A track owns three curve objects. Their float arrays and variable text are charged separately.
        const int fixedObjectAllowance = 512;
        Reserve(32L + (sizeof(long) + fixedObjectAllowance) * (long)count);
    }

    internal void ReserveFloats(int count) => Reserve(32L + sizeof(float) * (long)count);

    /// <summary>Includes a definition, its list backing store, and entries in the tree's lookup tables.</summary>
    internal void ReserveDefinition(int initialCapacity) =>
        Reserve(512L + sizeof(long) * (long)initialCapacity);

    /// <summary>Charges the reflected member, list growth and both text buffers used to decode its name.</summary>
    internal string? ReadMemberName(Gr2ExpandedFile file, Gr2Address nameSlot)
    {
        var address = file.ReadPointer(nameSlot);
        var bytes = address.HasValue ? file.ReadStringBytes(address.Value) : default;
        Reserve(256L + 2L * sizeof(char) * bytes.Length);
        return address.HasValue ? Windows1252.GetString(bytes) : null;
    }

    /// <summary>Checks space for a name and its qualified diagnostic paths before creating any of them.</summary>
    internal string? ReadName(Gr2ObjectMember member, int parentPathLength)
    {
        var file = member.Owner.Tree.File;
        var address = file.ReadPointer(member.Address);
        var bytes = address.HasValue ? file.ReadStringBytes(address.Value) : default;
        // Single quotes double in a semantic path. At a track, three independently retained
        // curve source strings can coexist with the name, parent/child paths and formatting
        // workspace. The fixed text covers the kind, index, component, section and offset.
        var longestPath = file.Container.Name.Length + (long)parentPathLength + 2L * bytes.Length + 128;
        Reserve(8 * (32 + sizeof(char) * longestPath));
        return address.HasValue ? Windows1252.GetString(bytes) : null;
    }

    private void Reserve(long bytes)
    {
        _token.ThrowIfCancellationRequested();
        if (bytes > _remaining)
            throw new Gr2AnimationBudgetExceededException(_maximumBytes);
        _remaining -= bytes;
    }
}

/// <summary>Indicates that this animation needs the ordinary conservative memory reservation.</summary>
internal sealed class Gr2AnimationBudgetExceededException(long maximumBytes)
    : NotSupportedException($"The decoded Granny 2 animation exceeds the {maximumBytes} byte reservation.");
