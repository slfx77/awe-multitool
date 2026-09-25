using System.Text;
using System.Text.Json;
using AweMultitool.Core.Formats.Scene;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Core.Operations;

/// <summary>Streams scene and chapter metadata through Shared's staged publication owner.</summary>
internal sealed class SceneRecordExportOperation : IExecutableOperation<SceneRecordExportRequest, bool>
{
    private const int JsonFlushThreshold = 16 * 1024;

    /// <summary>Serializes borrowed metadata off the UI thread and publishes only complete output.</summary>
    /// <param name="request">The retained document and exact destination.</param>
    /// <param name="cancellationToken">Cancels between records, output writes and publication.</param>
    /// <returns>True after publication; source, serialization and output failures propagate.</returns>
    public Task<bool> ExecuteAsync(SceneRecordExportRequest request, CancellationToken cancellationToken = default) =>
        Task.Run(() => WriteAsync(request, cancellationToken), cancellationToken);

    /// <summary>Runs the same staged operation for a synchronous CLI host.</summary>
    /// <param name="request">The document retained by the caller through completion.</param>
    /// <param name="cancellationToken">Cancels serialization and pre-publication work.</param>
    /// <returns>True only after the complete output replaces its destination.</returns>
    public static bool Execute(SceneRecordExportRequest request, CancellationToken cancellationToken = default) =>
        WriteAsync(request, cancellationToken).GetAwaiter().GetResult();

    /// <summary>Leaves an existing destination intact when serialization, flushing or cancellation fails.</summary>
    /// <param name="request">The borrowed input and exact output plan.</param>
    /// <param name="cancellationToken">The independent operation lifetime.</param>
    /// <returns>True after Shared publishes the finished temporary file; there is no post-publication cancellation check.</returns>
    private static async Task<bool> WriteAsync(SceneRecordExportRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await StagedStreamExport.WriteGeneratedAsync(request.Destination,
            (output, token) => SerializeAsync(request, output, token), overwrite: true,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Writes the original representation without assembling a whole serialized document.</summary>
    /// <param name="request">A scene or chapter whose metadata remains borrowed.</param>
    /// <param name="output">Shared's borrowed staging stream, left open.</param>
    /// <param name="cancellationToken">Cancellation between records and asynchronous writes.</param>
    /// <returns>Completion after all encoded bytes have reached the staging stream.</returns>
    private static async Task SerializeAsync(SceneRecordExportRequest request, Stream output, CancellationToken cancellationToken)
    {
        if (request.Scene is { } scene && request.AsJson)
        {
            await WriteJsonAsync(scene, output, cancellationToken).ConfigureAwait(false);
            return;
        }

        using var writer = new StreamWriter(output, new UTF8Encoding(false, true), 4096, leaveOpen: true);
        if (request.Scene is { } textScene)
            await WriteTextAsync(textScene, writer, cancellationToken).ConfigureAwait(false);
        else
            await WriteChapterAsync(request.Chapter!, writer, cancellationToken).ConfigureAwait(false);
        await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Retains the scene header, current-culture integer formatting and LF-delimited columns.</summary>
    /// <param name="scene">The borrowed scene metadata and name ranges.</param>
    /// <param name="writer">A borrowed UTF-8 writer.</param>
    /// <param name="cancellationToken">Cancellation between records and writes.</param>
    /// <returns>Completion after the header and every original-order record are written.</returns>
    private static async Task WriteTextAsync(SceneDocument scene, StreamWriter writer, CancellationToken cancellationToken)
    {
        await writer.WriteAsync($"# {scene.Name} generation {(int)scene.Generation}, {scene.BytesConsumed} of {scene.Length} byte(s)\n".AsMemory(),
            cancellationToken).ConfigureAwait(false);
        if (scene.SelfPath.Length > 0)
            await writer.WriteAsync($"# {scene.SelfPath}\n".AsMemory(), cancellationToken).ConfigureAwait(false);
        await writer.WriteAsync("offset\tcode\tversion\tlength\ttrailing\tblocks\tname\n".AsMemory(), cancellationToken).ConfigureAwait(false);
        foreach (var record in scene.Records)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await writer.WriteAsync($"{record.Offset}\t{record.Code}\t{record.Version}\t{record.Length}\t{record.TrailingLength}\t{record.ExtraBlocks}\t{record.Name}\n".AsMemory(),
                cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Retains chapter ordering, start markers and the platform newline used by the original text writer.</summary>
    /// <param name="chapter">The already parsed chapter entries.</param>
    /// <param name="writer">The borrowed UTF-8 writer.</param>
    /// <param name="cancellationToken">Cancellation between entries and writes.</param>
    /// <returns>Completion after the last entry and its newline are written.</returns>
    private static async Task WriteChapterAsync(ChapterIndex chapter, StreamWriter writer, CancellationToken cancellationToken)
    {
        foreach (var entry in chapter.Scenes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await writer.WriteAsync((entry.IsStart ? "start\t" : "\t").AsMemory(), cancellationToken).ConfigureAwait(false);
            await writer.WriteLineAsync(entry.Path.AsMemory(), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Retains JSON field order, indentation, escaping and finite numeric formatting with bounded pending records.</summary>
    /// <param name="scene">The retained scene; body fields are read before its source is released.</param>
    /// <param name="output">The borrowed staging stream.</param>
    /// <param name="cancellationToken">Cancellation between records and buffered flushes.</param>
    /// <returns>Completion after the JSON document is flushed, without a trailing newline.</returns>
    /// <exception cref="ArgumentException">A body coordinate is not a finite JSON number.</exception>
    private static async Task WriteJsonAsync(SceneDocument scene, Stream output, CancellationToken cancellationToken)
    {
        using var writer = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = true, NewLine = Environment.NewLine });
        writer.WriteStartObject();
        writer.WriteString("name", scene.Name);
        writer.WriteNumber("generation", (int)scene.Generation);
        writer.WriteString("selfPath", scene.SelfPath);
        writer.WriteNumber("bytesConsumed", scene.BytesConsumed);
        writer.WriteNumber("length", scene.Length);
        writer.WriteBoolean("complete", scene.IsComplete);
        writer.WriteStartArray("records");
        foreach (var record in scene.Records)
        {
            cancellationToken.ThrowIfCancellationRequested();
            writer.WriteStartObject();
            writer.WriteNumber("offset", record.Offset);
            writer.WriteString("code", record.Code);
            writer.WriteNumber("version", record.Version);
            writer.WriteNumber("length", record.Length);
            writer.WriteNumber("trailingLength", record.TrailingLength);
            writer.WriteNumber("extraBlocks", record.ExtraBlocks);
            writer.WriteString("name", record.Name);
            if (SceneBody.TryParse(record) is { } body)
            {
                writer.WriteNumber("x", body.X);
                writer.WriteNumber("y", body.Y);
                writer.WriteNumber("depth", body.Depth);
            }
            writer.WriteEndObject();
            if (writer.BytesPending >= JsonFlushThreshold)
                await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
        await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
    }
}
