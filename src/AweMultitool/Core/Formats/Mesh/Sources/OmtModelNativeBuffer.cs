// SPDX-License-Identifier: 0BSD
using Slfx77.Multitool.Core.Models;
using SharedModelDocument = Slfx77.Multitool.Core.Models.ModelDocument;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Accounts for source metadata incrementally so repeated material variants cannot grow an unbounded document.</summary>
internal sealed class OmtModelNativeBuffer
{
    private readonly List<SceneNativeState> _rows = [];
    /// <summary>The owned source rows, exposed without allowing unaccounted mutations.</summary>
    internal IReadOnlyList<SceneNativeState> Rows => _rows;
    /// <summary>The accumulated raw bytes and UTF-16 metadata payload.</summary>
    internal long PayloadBytes { get; private set; }

    /// <summary>Appends one immutable row after checking the shared document's exact aggregate limits.</summary>
    internal void Add(SceneNativeState row)
    {
        var bytes = (long)row.PayloadJson.Length * 2 + row.RawByteLength;
        if (_rows.Count == SharedModelDocument.MaximumNativeStates ||
            bytes > SharedModelDocument.MaximumNativePayloadBytes - PayloadBytes)
            throw new NotSupportedException("OMT source metadata exceeds the shared document's retained payload budget.");
        _rows.Add(row);
        PayloadBytes += bytes;
    }

    /// <summary>Appends bounded source rows without rescanning earlier metadata for each material.</summary>
    internal void AddRange(IEnumerable<SceneNativeState> rows, CancellationToken cancellationToken)
    {
        foreach (var row in rows) { cancellationToken.ThrowIfCancellationRequested(); Add(row); }
    }
}
