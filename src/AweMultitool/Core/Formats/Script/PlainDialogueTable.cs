// SPDX-License-Identifier: 0BSD
using System.Security.Cryptography;
using AweMultitool.Core.BinaryIO;

namespace AweMultitool.Core.Formats.Script;

/// <summary>Reads the authored Windows-1252 dialogue text shipped with Nighty Nightmare.</summary>
internal static class PlainDialogueTable
{
    private const int MaximumBytes = 1024 * 1024;
    private const string HeaderPrefix = "Scene\tConver.\t";

    internal static ScriptTableReadResult? TryRead(Stream source, string name, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var length = source.Length;
        if (length is <= 0 or > MaximumBytes) return null;
        var bytes = new byte[(int)length];
        source.ReadExactly(bytes);
        token.ThrowIfCancellationRequested();
        if (source.ReadByte() >= 0) throw new IOException("The dialogue table changed while it was read.");
        var text = Windows1252.GetString(bytes);
        if (!text.StartsWith(HeaderPrefix, StringComparison.OrdinalIgnoreCase)) return null;
        var original = text.Split('\n');
        var lines = new List<ScriptLine>(original.Length);
        for (var i = 0; i < original.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var terminated = i + 1 < original.Length;
            var row = original[i].TrimEnd('\r');
            if (row.Length == 0 && !terminated) break;
            lines.Add(new ScriptLine
            {
                Index = i,
                Text = row,
                Fields = row.Split('\t'),
                ByteCount = original[i].Length + (terminated ? 1 : 0),
                EndsWithNewLine = terminated
            });
        }

        if (!lines[0].Fields.Contains("Speaker", StringComparer.OrdinalIgnoreCase) ||
            !lines[0].Fields.Contains("Line", StringComparer.OrdinalIgnoreCase)) return null;
        var table = new ScriptTable
        {
            Name = name, Kind = ScriptTableKind.Dialogue, Lines = lines.AsReadOnly(), BytesConsumed = bytes.Length
        };
        return new ScriptTableReadResult(table, Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }
}
