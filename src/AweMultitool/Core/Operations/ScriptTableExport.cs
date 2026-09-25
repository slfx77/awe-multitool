using System.Globalization;
using System.Text;
using Slfx77.Multitool.Core.Operations;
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
        using var writer = new StringWriter(CultureInfo.CurrentCulture);
        WriteTsvRowsAsync(table, relativePath, writer).GetAwaiter().GetResult();
        return writer.ToString();
    }

    /// <summary>Serializes ordered TSV rows to a borrowed writer without assembling a complete table string.</summary>
    /// <param name="table">The decoded table, unchanged until its rows finish writing.</param>
    /// <param name="relativePath">The CLI's source name, retained verbatim without escaping.</param>
    /// <param name="destination">The caller-owned writer, which remains open and is not flushed here.</param>
    /// <param name="cancellationToken">Cancels between rows and during each field write.</param>
    /// <returns>Completion after all rows have been written with LF terminators and embedded text tabs replaced by spaces.</returns>
    public static async Task WriteTsvRowsAsync(ScriptTable table, string relativePath, TextWriter destination,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(destination);
        cancellationToken.ThrowIfCancellationRequested();
        var kind = table.Kind.ToString();
        foreach (var line in table.Lines)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await destination.WriteAsync(relativePath.AsMemory(), cancellationToken).ConfigureAwait(false);
            await destination.WriteAsync("\t".AsMemory(), cancellationToken).ConfigureAwait(false);
            await destination.WriteAsync(kind.AsMemory(), cancellationToken).ConfigureAwait(false);
            await destination.WriteAsync("\t".AsMemory(), cancellationToken).ConfigureAwait(false);
            await destination.WriteAsync(line.Index.ToString(CultureInfo.CurrentCulture).AsMemory(), cancellationToken).ConfigureAwait(false);
            await destination.WriteAsync("\t".AsMemory(), cancellationToken).ConfigureAwait(false);
            await destination.WriteAsync(line.Text.Replace('\t', ' ').AsMemory(), cancellationToken).ConfigureAwait(false);
            await destination.WriteAsync("\n".AsMemory(), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Publishes merged TSV incrementally, borrowing one parsed table at a time from a single enumeration.</summary>
    /// <param name="destination">The exact output path; an existing file survives cancellation or producer/write failure.</param>
    /// <param name="tables">The ordered, possibly lazy table producer. Independent outputs it publishes remain intact on failure.</param>
    /// <param name="cancellationToken">Cancels table production, row writes, flushing and final publication.</param>
    /// <returns>Completion after Shared atomically publishes strict UTF-8 without a BOM; no table collection is retained.</returns>
    public static Task WriteTsvAsync(string destination,
        IEnumerable<(ScriptTable Table, string RelativePath)> tables, CancellationToken cancellationToken = default)
        => WriteTsvAsync(destination, tables, overwrite: true, cancellationToken);

    /// <summary>Streams merged TSV with an explicit overwrite policy while preserving the established command's exact row format.</summary>
    /// <param name="destination">The exact output path; existing bytes survive prepublication failure or cancellation.</param>
    /// <param name="tables">The ordered borrowed table producer, enumerated once without retaining formatted output.</param>
    /// <param name="overwrite">Whether successfully staged output may replace the destination.</param>
    /// <param name="cancellationToken">Cancels table production, serialization and publication.</param>
    /// <returns>Completion after atomic strict UTF-8 publication; refusal to replace an existing output throws an I/O exception.</returns>
    public static async Task WriteTsvAsync(string destination,
        IEnumerable<(ScriptTable Table, string RelativePath)> tables, bool overwrite,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tables);
        await StagedStreamExport.WriteGeneratedAsync(destination, async (output, token) =>
        {
            using var writer = new StreamWriter(output, new UTF8Encoding(false, true), 4096, leaveOpen: true);
            await writer.WriteAsync(TsvHeader.AsMemory(), token).ConfigureAwait(false);
            foreach (var (table, relativePath) in tables)
            {
                token.ThrowIfCancellationRequested();
                await WriteTsvRowsAsync(table, relativePath, writer, token).ConfigureAwait(false);
            }
            await writer.FlushAsync(token).ConfigureAwait(false);
        }, overwrite: overwrite, cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
