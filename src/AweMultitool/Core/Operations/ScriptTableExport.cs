using System.Text;
using System.Text.Json;
using AweMultitool.Core.Formats.Script;

namespace AweMultitool.Core.Operations;

/// <summary>Preserves the established script command's JSON fields and TSV formatting outside command/UI classes.</summary>
internal static class ScriptTableExport
{
    /// <summary>The existing merged TSV header, including its invariant LF terminator.</summary>
    public const string TsvHeader = "file\tkind\tline\ttext\n";

    /// <summary>Serializes authored line order, indices, text and fields with the original JSON property order and indentation.</summary>
    /// <param name="table">The decoded source table.</param>
    /// <param name="destination">The exact JSON path, published only after successful serialization.</param>
    public static void WriteJson(ScriptTable table, string destination)
    {
        Slfx77.Multitool.Core.Operations.StagedStreamExport.WriteGeneratedAsync(destination,
            (output, token) => WriteJsonAsync(table, output, token), overwrite: true).GetAwaiter().GetResult();
    }

    /// <summary>Streams the established JSON fields without constructing a second table tree or complete output string.</summary>
    /// <param name="table">The borrowed decoded table, unchanged through completion.</param>
    /// <param name="destination">The caller-owned output stream, which remains open.</param>
    /// <param name="cancellationToken">Cancels between fields/lines and during writes.</param>
    /// <returns>Completion after all JSON bytes are flushed; buffering is bounded by 64 KiB plus the largest serialized line.</returns>
    public static async Task WriteJsonAsync(ScriptTable table, Stream destination, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(table);
        cancellationToken.ThrowIfCancellationRequested();
        using var writer = new Utf8JsonWriter(destination, new JsonWriterOptions { Indented = true, NewLine = Environment.NewLine });
        writer.WriteStartObject();
        writer.WriteString("name", table.Name);
        writer.WriteString("kind", table.Kind.ToString());
        writer.WriteNumber("lineCount", table.Lines.Count);
        writer.WriteStartArray("lines");
        foreach (var line in table.Lines)
        {
            cancellationToken.ThrowIfCancellationRequested();
            writer.WriteStartObject();
            writer.WriteNumber("index", line.Index);
            writer.WriteString("text", line.Text);
            writer.WriteStartArray("fields");
            foreach (var field in line.Fields)
            {
                cancellationToken.ThrowIfCancellationRequested();
                writer.WriteStringValue(field);
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
            if (writer.BytesPending >= 64 * 1024)
                await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
        await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Produces one TSV row per authored line, replacing only embedded text tabs with spaces.</summary>
    /// <param name="table">The decoded table with its original kind and line indices.</param>
    /// <param name="relativePath">The CLI's existing relative source name, retained verbatim.</param>
    /// <returns>Ordered rows with LF terminators and no header.</returns>
    public static string TsvRows(ScriptTable table, string relativePath)
    {
        var builder = new StringBuilder();
        foreach (var line in table.Lines)
        {
            builder.Append(relativePath).Append('\t')
                .Append(table.Kind).Append('\t')
                .Append(line.Index).Append('\t')
                .Append(line.Text.Replace('\t', ' ')).Append('\n');
        }
        return builder.ToString();
    }
}
