using System.Collections;
using AweMultitool.Core.Formats.Scene;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Supplies enough valid records to reach disk before a deterministic producer cancellation or failure.</summary>
/// <param name="record">The immutable metadata occurrence repeated without allocating a full input list.</param>
/// <param name="afterPrefix">Invoked only after 256 records were consumed by the real serializer.</param>
internal sealed class SceneRecordPublicationSequence(SceneRecord record, Action afterPrefix) : IReadOnlyList<SceneRecord>
{
    public int Count => 257;

    /// <summary>Returns an admitted record and triggers the boundary action at the final occurrence.</summary>
    /// <param name="index">The requested zero-based occurrence.</param>
    /// <returns>The borrowed record, unless the boundary action throws.</returns>
    public SceneRecord this[int index]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
            if (index == 256) afterPrefix();
            return record;
        }
    }

    /// <summary>Produces a complete prefix before exposing the cancellation/failure boundary.</summary>
    /// <returns>The lazy, ordered metadata sequence.</returns>
    public IEnumerator<SceneRecord> GetEnumerator()
    {
        for (var index = 0; index < Count; index++) yield return this[index];
    }

    /// <summary>Provides the same sequence to nongeneric enumeration.</summary>
    /// <returns>The generic iterator.</returns>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
