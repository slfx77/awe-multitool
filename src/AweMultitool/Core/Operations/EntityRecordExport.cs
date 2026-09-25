using System.Globalization;
using System.Text.Json;
using AweMultitool.Core.Formats.Gen4;

namespace AweMultitool.Core.Operations;

/// <summary>Streams the established generation-4 level metadata formats outside presentation classes.</summary>
internal static class EntityRecordExport
{
    /// <summary>Writes the original text header and ordered entity rows with LF terminators.</summary>
    /// <param name="level">The borrowed parsed document.</param>
    /// <param name="output">The borrowed text writer, not flushed or closed here.</param>
    /// <param name="cancellationToken">Cancellation between rows and during writes.</param>
    /// <returns>Completion after all rows; auxiliary storage is bounded by the largest row.</returns>
    public static async Task WriteTextAsync(LevelDocument level, TextWriter output, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var header = string.Create(CultureInfo.CurrentCulture,
            $"# {level.Name}, version {level.Version}, {level.BytesConsumed} of {level.Length} byte(s)\noffset\tcode\tclass\tname\ttail\tanim\tprops\n");
        await output.WriteAsync(header.AsMemory(), cancellationToken).ConfigureAwait(false);
        foreach (var entity in level.Objects)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var row = string.Create(CultureInfo.CurrentCulture,
                $"{entity.Offset}\t{entity.Code}\t{entity.ClassName}\t{entity.Name}\t{entity.TailLength}\t{entity.AnimCount}\t{entity.Properties.Count}\n");
            await output.WriteAsync(row.AsMemory(), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Writes ordered JSON fields, preserving case-sensitive last-assignment property resolution.</summary>
    /// <param name="level">The borrowed document, unchanged through completion.</param>
    /// <param name="output">The borrowed writable stream, left open.</param>
    /// <param name="cancellationToken">Cancellation between objects/properties and during flushes.</param>
    /// <returns>Completion after flushing; storage is bounded by one object's property index and 64 KiB plus the largest string.</returns>
    public static async Task WriteJsonAsync(LevelDocument level, Stream output, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var writer = new Utf8JsonWriter(output,
            new JsonWriterOptions { Indented = true, NewLine = Environment.NewLine });
        writer.WriteStartObject();
        writer.WriteString("name", level.Name);
        writer.WriteNumber("version", level.Version);
        writer.WriteBoolean("complete", level.IsComplete);
        writer.WriteBoolean("hasWalkGrid", level.HasWalkGrid);
        writer.WriteStartArray("objects");
        foreach (var entity in level.Objects)
        {
            cancellationToken.ThrowIfCancellationRequested();
            writer.WriteStartObject();
            writer.WriteNumber("offset", entity.Offset);
            writer.WriteString("code", entity.Code);
            writer.WriteString("class", entity.ClassName);
            writer.WriteString("name", entity.Name);
            writer.WriteNumber("tail", entity.TailLength);
            writer.WriteNumber("animCount", entity.AnimCount);
            writer.WriteStartObject("properties");
            // Updating a value keeps its first insertion position, matching the old JsonObject output.
            var properties = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (key, value) in entity.Properties)
            {
                cancellationToken.ThrowIfCancellationRequested();
                properties[key] = value;
            }
            foreach (var (key, value) in properties)
            {
                cancellationToken.ThrowIfCancellationRequested();
                writer.WriteString(key, value);
                if (writer.BytesPending >= 64 * 1024)
                    await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            writer.WriteEndObject();
            writer.WriteEndObject();
            if (writer.BytesPending >= 64 * 1024)
                await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
        await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
    }
}
