using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace AweMultitool.Core.Formats.Level;

/// <summary>
///     Renders a parsed level as JSON, one document per <c>.gam</c>. The CLI's <c>gam --json</c> and the
///     Scripts tab's export both write through here, so their output is identical by construction.
/// </summary>
public static class GamJsonWriter
{
    /// <summary>
    ///     Writing options for the JSON export.
    /// </summary>
    /// <remarks>
    ///     The shipped data contains real NaNs — <c>level1_b.gam</c>'s <c>3GRO</c> declares
    ///     <c>ResetToStop</c> as one — and JSON has no literal for them. Without
    ///     <see cref="JsonNumberHandling.AllowNamedFloatingPointLiterals" /> the value is accepted into the
    ///     tree and then throws on serialisation, which took the export down after 5 of 30 levels. The
    ///     alternative, substituting zero, would silently turn a designer's "unset" into a real number.
    /// </remarks>
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    public static JsonObject ToJson(GamLevel level)
    {
        ArgumentNullException.ThrowIfNull(level);

        var objects = new JsonArray();
        foreach (var entity in level.Objects)
        {
            var properties = new JsonObject();
            foreach (var property in entity.Properties)
            {
                // Words stay numbers unless they are four-character codes, so a consumer can read
                // SpriteIndex arithmetically without unwrapping a string first.
                properties[property.Name] = property.Kind switch
                {
                    GamValueKind.Text => JsonValue.Create(property.Text ?? ""),
                    GamValueKind.Real => JsonValue.Create(property.Real ?? 0f),
                    GamValueKind.Word or GamValueKind.Enumeration when property.IsCode =>
                        JsonValue.Create(property.Display()),
                    GamValueKind.Word or GamValueKind.Enumeration => JsonValue.Create(property.Word ?? 0),
                    _ => JsonValue.Create("0x" + Convert.ToHexString(property.Raw))
                };
            }

            objects.Add(new JsonObject
            {
                ["class"] = entity.ClassCode,
                ["tag"] = entity.Tag,
                ["properties"] = properties
            });
        }

        return new JsonObject
        {
            ["levelId"] = level.LevelId,
            ["objectCount"] = level.Objects.Count,
            ["objects"] = objects
        };
    }

    /// <summary>Writes <paramref name="level" /> as <c>&lt;stem&gt;.json</c> under a directory.</summary>
    /// <returns>The path written.</returns>
    public static string Write(GamLevel level, string sourceFileName, string outputDirectory)
    {
        var outputPath = Path.Combine(
            outputDirectory, Path.GetFileNameWithoutExtension(sourceFileName) + ".json");
        WriteTo(level, outputPath);
        return outputPath;
    }

    /// <summary>
    ///     Writes <paramref name="level" /> to an exact path, creating the directory. Callers exporting
    ///     a whole scan pass a path that keeps the source tree's shape — level file names repeat
    ///     between installs, so flattening them onto their stems overwrites silently.
    /// </summary>
    public static void WriteTo(GamLevel level, string outputPath)
    {
        var directory = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(outputPath, ToJson(level).ToJsonString(JsonOptions));
    }
}