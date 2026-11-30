// SPDX-License-Identifier: 0BSD
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Granny;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Retains exact parsed Granny 1 record payloads independently of derived geometry and animation.</summary>
/// <remarks>Section/record ordinals and tags retain identity. File prefixes, table offsets and terminators
/// are not reconstructed or represented as retained encoded files.</remarks>
internal sealed class GrnAppearanceMetadata
{
    private const long MaximumBytes = 128L * 1024 * 1024;
    private const int MaximumIdentityCharacters = 32768;
    private long _bytes;

    /// <summary>Gets privately accumulated immutable record snapshots in source traversal order.</summary>
    internal List<SceneNativeState> States { get; } = [];

    /// <summary>Copies parsed model or explicit animation records without retaining their borrowed source buffers.</summary>
    /// <param name="source">The parsed source, borrowed only until this method returns.</param>
    /// <param name="role">The invariant model or animation role.</param>
    /// <param name="identity">The owner's exact source identity, or null when unavailable.</param>
    /// <param name="cancellationToken">Cancels admission, traversal and publication of each copied record.</param>
    /// <exception cref="NotSupportedException">Record count, identity text or raw/text retention exceeds its budget.</exception>
    /// <exception cref="OperationCanceledException">The preparation is obsolete.</exception>
    internal void Capture(GrannyFile source, string role, string? identity, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (source.Name.Length > MaximumIdentityCharacters || identity?.Length > MaximumIdentityCharacters)
            throw new NotSupportedException("Granny appearance source identity exceeds 32,768 characters.");
        long rows = States.Count;
        long rawBytes = _bytes;
        foreach (var records in source.Sections.Select(section => section.Records))
        {
            cancellationToken.ThrowIfCancellationRequested();
            rows += 1L + records.Count;
            if (rows > ModelDocument.MaximumNativeStates)
                throw new NotSupportedException("Granny appearance retention exceeds 65,536 native-state rows.");
            foreach (var length in records.Select(record => record.Payload.Length))
            {
                cancellationToken.ThrowIfCancellationRequested();
                rawBytes += length;
                if (length > SceneNativeState.MaximumRawBytes || rawBytes > MaximumBytes)
                    throw new NotSupportedException("Granny appearance retention exceeds its 64 MiB record or 128 MiB aggregate budget.");
            }
        }
        for (var sectionIndex = 0; sectionIndex < source.Sections.Count; sectionIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var section = source.Sections[sectionIndex];
            Append("awt.grn.appearance-section", new JsonObject
            {
                ["role"] = role,
                ["sourceName"] = source.Name,
                ["sourceIdentity"] = identity,
                ["sectionIndex"] = sectionIndex,
                ["sectionTag"] = section.Tag,
                ["recordCount"] = section.Records.Count,
                ["retention"] = "Parsed tags, descendant counts and exact record payloads; encoded file prefix and section-table layout are not retained."
            }, null, cancellationToken);
            for (var recordIndex = 0; recordIndex < section.Records.Count; recordIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var record = section.Records[recordIndex];
                Append("awt.grn.appearance-record", new JsonObject
                {
                    ["role"] = role,
                    ["sectionIndex"] = sectionIndex,
                    ["recordIndex"] = recordIndex,
                    ["tag"] = record.Tag,
                    ["descendantCount"] = record.DescendantCount,
                    ["payloadLength"] = record.Payload.Length
                }, record.Payload, cancellationToken);
            }
        }
    }

    /// <summary>Admits text and optional raw payload before one immutable record copy and publication.</summary>
    /// <param name="kind">The invariant application-owned payload schema.</param>
    /// <param name="payload">Private metadata for one section or record.</param>
    /// <param name="raw">The exact parsed payload, including an explicitly empty record, or null for a section.</param>
    /// <param name="cancellationToken">Cancellation before and after the bounded copy.</param>
    private void Append(string kind, JsonObject payload, ReadOnlyMemory<byte>? raw, CancellationToken cancellationToken)
    {
        var json = payload.ToJsonString();
        var bytes = 2L * json.Length + (raw?.Length ?? 0);
        if (bytes > MaximumBytes - _bytes)
            throw new NotSupportedException("Granny appearance raw and metadata retention exceeds 128 MiB.");
        cancellationToken.ThrowIfCancellationRequested();
        var state = new SceneNativeState(new(SceneElementKind.Document), kind, 1, json, rawBytes: raw);
        cancellationToken.ThrowIfCancellationRequested();
        States.Add(state);
        _bytes += bytes;
    }
}
