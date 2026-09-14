using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Script;

namespace AweMultitool.Core.Operations;

/// <summary>Preserves the established script command's JSON fields and TSV formatting outside command/UI classes.</summary>
internal static class ScriptTableExport
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>The existing merged TSV header, including its invariant LF terminator.</summary>
    public const string TsvHeader = "file\tkind\tline\ttext\n";

    /// <summary>Serializes authored line order, indices, text and fields with the original JSON property order and indentation.</summary>
    /// <param name="table">The decoded source table.</param>
    /// <param name="destination">The exact JSON path; directory creation follows document construction as before.</param>
    public static void WriteJson(ScriptTable table, string destination)
    {
        var lines = new JsonArray();
        foreach (var line in table.Lines)
        {
            var fields = new JsonArray();
            foreach (var field in line.Fields) fields.Add(JsonValue.Create(field));
            lines.Add(new JsonObject
            {
                ["index"] = line.Index,
                ["text"] = line.Text,
                ["fields"] = fields
            });
        }
        var document = new JsonObject
        {
            ["name"] = table.Name,
            ["kind"] = table.Kind.ToString(),
            ["lineCount"] = table.Lines.Count,
            ["lines"] = lines
        };
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.WriteAllText(destination, document.ToJsonString(JsonOptions));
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
