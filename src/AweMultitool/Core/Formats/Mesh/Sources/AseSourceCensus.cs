// SPDX-License-Identifier: 0BSD
using System.Text.Json.Nodes;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Enumerates original ASE syntax before parsing and retains uninterpreted fields as bounded native metadata.</summary>
internal static class AseSourceCensus
{
    /// <summary>Scans every keyword, quoted value and block boundary without deriving the denominator from parsed meshes.</summary>
    /// <param name="text">The complete decoded source text.</param>
    /// <param name="cancellationToken">Cancels between bounded character runs.</param>
    /// <returns>All keyword occurrences in original order, including unrecognized blocks.</returns>
    /// <exception cref="InvalidDataException">Quotes, braces or top-level syntax are malformed.</exception>
    /// <exception cref="NotSupportedException">Syntax depth, field length or census limits are exceeded.</exception>
    internal static IReadOnlyList<AseSourceField> Scan(string text, CancellationToken cancellationToken)
    {
        var rows = new List<AseSourceField>();
        var parents = new Stack<string>();
        var index = 0;
        while (index < text.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (char.IsWhiteSpace(text[index])) { index++; continue; }
            if (text[index] == '}')
            {
                if (!parents.TryPop(out _)) throw new InvalidDataException("ASE contains an unmatched closing brace.");
                index++; continue;
            }
            if (text[index] != '*') throw new InvalidDataException($"ASE expected a keyword at character {index}.");
            var offset = index++;
            while (index < text.Length && (char.IsAsciiLetterOrDigit(text[index]) || text[index] == '_')) index++;
            if (index == offset + 1) throw new InvalidDataException("ASE contains an empty keyword.");
            var tag = text[offset..index];
            if (tag.Length > 256) throw new NotSupportedException("ASE keyword exceeds 256 characters.");
            var valueStart = index;
            var quoted = false;
            while (index < text.Length)
            {
                if ((index & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
                var value = text[index];
                if (value == '"') quoted = !quoted;
                if (!quoted && value is '*' or '{' or '}') break;
                index++;
                if (index - valueStart > 65536) throw new NotSupportedException("ASE field exceeds 65,536 characters.");
            }
            if (quoted) throw new InvalidDataException("ASE contains an unterminated quoted value.");
            if (rows.Count == ModelSourceCoverage.MaximumElements)
                throw new NotSupportedException("ASE exceeds the shared source-census limit of 65,536 fields.");
            var path = string.Join('/', parents.Reverse());
            rows.Add(new(rows.Count, offset, path, tag, text[valueStart..index].Trim(), IsTyped(path, tag)));
            if (index < text.Length && text[index] == '{')
            {
                if (parents.Count == 32) throw new NotSupportedException("ASE nesting exceeds 32 blocks.");
                parents.Push(tag);
                index++;
            }
        }
        if (parents.Count != 0) throw new InvalidDataException("ASE contains an unterminated block.");
        return rows.AsReadOnly();
    }

    /// <summary>Finds the exact top-level scene FPS declaration without treating parser fallback values or nested lookalikes as authored data.</summary>
    /// <param name="fields">The original keyword census, independently scanned before strict parsing.</param>
    /// <param name="cancellationToken">Cancels source-field traversal.</param>
    /// <returns>The original scene-rate field, or null when the file did not declare it.</returns>
    /// <remarks>The strict parser has already rejected duplicate scene/rate tags and validated the numeric value.</remarks>
    internal static AseSourceField? FindAuthoredFrameRate(IReadOnlyList<AseSourceField> fields,
        CancellationToken cancellationToken)
    {
        foreach (var field in fields)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (field.Path == "*SCENE" && field.Tag == "*SCENE_FRAMESPEED") return field;
        }
        return null;
    }

    /// <summary>Recognizes only exact geometry array paths that the strict parser and document builder preserve.</summary>
    private static bool IsTyped(string path, string tag)
    {
        var prefix = "*GEOMOBJECT/";
        if (!path.StartsWith(prefix, StringComparison.Ordinal)) return false;
        var mesh = path[prefix.Length..];
        if (mesh.StartsWith("*MESH_ANIMATION/", StringComparison.Ordinal)) mesh = mesh[16..];
        return (mesh, tag) switch
        {
            ("*MESH/*MESH_VERTEX_LIST", "*MESH_VERTEX") => true,
            ("*MESH/*MESH_TVERTLIST", "*MESH_TVERT") => true,
            ("*MESH/*MESH_TFACELIST", "*MESH_TFACE") => true,
            ("*MESH/*MESH_NORMALS", "*MESH_FACENORMAL" or "*MESH_VERTEXNORMAL") => true,
            _ => false
        };
    }

    /// <summary>Retains scalar declarations and unknown fields without duplicating typed point, UV or normal arrays.</summary>
    /// <param name="fields">The independent source census.</param>
    /// <param name="cancellationToken">Cancels before constructing each metadata row.</param>
    /// <returns>Bounded JSON rows with exact source offsets, parents, keywords and lexical values.</returns>
    internal static IEnumerable<SceneNativeState> RetainMetadata(IReadOnlyList<AseSourceField> fields,
        CancellationToken cancellationToken)
    {
        foreach (var field in fields)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (field.Typed) continue;
            yield return new SceneNativeState(new(SceneElementKind.Document), "awt.ase.field", 1,
                new JsonObject
                {
                    ["identity"] = field.Identity,
                    ["characterOffset"] = field.Offset,
                    ["parent"] = field.Path,
                    ["tag"] = field.Tag,
                    ["values"] = field.Values,
                    ["interpretation"] = "Original declaration retained; this metadata does not imply rendered support."
                }.ToJsonString());
        }
    }
}
