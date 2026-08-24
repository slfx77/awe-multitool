using System.CommandLine;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using AweMultitool.Core.Formats.Level;
using Spectre.Console;

namespace AweMultitool.CLI;

/// <summary>Inspects the <c>.gam</c> entity files that place objects in a level.</summary>
public static class GamCommand
{
    public static Command Create()
    {
        var inputArgument = new Argument<string>("input")
        {
            Description = "A .gam file, or a directory of them",
        };
        var jsonOption = new Option<string?>("-j", "--json")
        {
            Description = "Write one .json per level to this directory",
        };
        var classOption = new Option<string?>("-c", "--class")
        {
            Description = "List only objects of this class code or object tag, with every property",
        };
        var verboseOption = new Option<bool>("-v", "--verbose")
        {
            Description = "Report every object rather than a class census",
        };

        var command = new Command("gam", "Inspect level entity placement (.gam)");
        command.Arguments.Add(inputArgument);
        command.Options.Add(jsonOption);
        command.Options.Add(classOption);
        command.Options.Add(verboseOption);

        command.SetAction((parseResult, cancellationToken) => Task.FromResult(Execute(
            parseResult.GetValue(inputArgument)!,
            parseResult.GetValue(jsonOption),
            parseResult.GetValue(classOption),
            parseResult.GetValue(verboseOption),
            cancellationToken)));

        return command;
    }

    internal static int Execute(
        string input, string? jsonDirectory, string? classFilter, bool verbose,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string[] files;
        if (Directory.Exists(input))
        {
            files = Directory.GetFiles(input, "*.gam", SearchOption.AllDirectories);
        }
        else if (File.Exists(input))
        {
            files = [input];
        }
        else
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] Not found: {Markup.Escape(input)}");
            return 1;
        }

        Array.Sort(files, StringComparer.OrdinalIgnoreCase);

        var totalObjects = 0;
        var failed = 0;
        var classTotals = new SortedDictionary<string, int>(StringComparer.Ordinal);

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            GamLevel level;
            try
            {
                level = GamFile.Parse(File.ReadAllBytes(file), Path.GetFileName(file));
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException)
            {
                failed++;
                AnsiConsole.MarkupLine(
                    $"[red]{Markup.Escape(Path.GetFileName(file))}: {Markup.Escape(ex.Message)}[/]");
                continue;
            }

            totalObjects += level.Objects.Count;
            foreach (var classCode in level.Objects.Select(entity => entity.ClassCode))
            {
                classTotals[classCode] = classTotals.GetValueOrDefault(classCode) + 1;
            }

            var length = new FileInfo(file).Length;
            var consumed = level.BytesConsumed == length
                ? "[green]exact[/]"
                : $"[yellow]{level.BytesConsumed:N0}/{length:N0} bytes[/]";

            AnsiConsole.MarkupLine(
                $"[green]{Markup.Escape(Path.GetFileName(file))}[/] " +
                $"id '{Markup.Escape(level.LevelId)}' {level.Objects.Count} object(s), {consumed}");

            if (classFilter is not null)
            {
                ReportFiltered(level, classFilter);
            }
            else if (verbose)
            {
                ReportObjects(level);
            }

            if (jsonDirectory is not null)
            {
                WriteJson(level, file, jsonDirectory);
            }
        }

        if (files.Length > 1)
        {
            AnsiConsole.MarkupLine(
                $"\n[bold]{files.Length - failed}/{files.Length} file(s) parsed[/], " +
                $"{totalObjects:N0} object(s) across {classTotals.Count} class(es).");

            foreach (var (classCode, count) in classTotals.OrderByDescending(kv => kv.Value).Take(12))
            {
                AnsiConsole.MarkupLine($"    {Markup.Escape(classCode)} [grey]{count}[/]");
            }
        }

        return failed > 0 ? 1 : 0;
    }

    private static void ReportObjects(GamLevel level)
    {
        foreach (var entity in level.Objects)
        {
            var position = entity.Position;
            AnsiConsole.MarkupLine(
                $"    {Markup.Escape(entity.ClassCode)} {Markup.Escape(entity.Tag)} " +
                $"[grey]({position.X:F0}, {position.Y:F0}, {position.Z:F0}) " +
                $"{entity.Properties.Count} propert(ies)[/]");
        }
    }

    private static void ReportFiltered(GamLevel level, string filter)
    {
        foreach (var entity in level.Objects)
        {
            if (!entity.ClassCode.Equals(filter, StringComparison.OrdinalIgnoreCase) &&
                !entity.Tag.Equals(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            AnsiConsole.MarkupLine($"    [bold]{Markup.Escape(entity.ClassCode)} {Markup.Escape(entity.Tag)}[/]");
            foreach (var property in entity.Properties)
            {
                AnsiConsole.MarkupLine(
                    $"      {Markup.Escape(property.Name)} " +
                    $"[grey]{property.Kind}[/] = {Markup.Escape(property.Display())}");
            }
        }
    }

    private static void WriteJson(GamLevel level, string sourcePath, string outputDirectory)
    {
        Directory.CreateDirectory(outputDirectory);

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
                    _ => JsonValue.Create("0x" + Convert.ToHexString(property.Raw)),
                };
            }

            objects.Add(new JsonObject
            {
                ["class"] = entity.ClassCode,
                ["tag"] = entity.Tag,
                ["properties"] = properties,
            });
        }

        var document = new JsonObject
        {
            ["levelId"] = level.LevelId,
            ["objectCount"] = level.Objects.Count,
            ["objects"] = objects,
        };

        var outputPath = Path.Combine(
            outputDirectory, Path.GetFileNameWithoutExtension(sourcePath) + ".json");
        File.WriteAllText(outputPath, document.ToJsonString(JsonOptions));
    }

    /// <summary>
    /// Writing options for the JSON export.
    /// </summary>
    /// <remarks>
    /// The shipped data contains real NaNs — <c>level1_b.gam</c>'s <c>3GRO</c> declares
    /// <c>ResetToStop</c> as one — and JSON has no literal for them. Without
    /// <see cref="JsonNumberHandling.AllowNamedFloatingPointLiterals"/> the value is accepted into the
    /// tree and then throws on serialisation, which took the export down after 5 of 30 levels. The
    /// alternative, substituting zero, would silently turn a designer's "unset" into a real number.
    /// </remarks>
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };
}
