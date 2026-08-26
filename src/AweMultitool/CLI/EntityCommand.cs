using System.CommandLine;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Gen4;
using Spectre.Console;

namespace AweMultitool.CLI;

/// <summary>Reads the generation-4 entity files — level files, class descriptions and scripts.</summary>
public static class EntityCommand
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static Command Create()
    {
        var inputArgument = new Argument<string>("input")
        {
            Description = "A level file, a .def, a .txt script, or a directory of them",
        };
        var outputOption = new Option<string?>("-o", "--output")
        {
            Description = "Write each file's decoded contents as text into this directory",
        };
        var jsonOption = new Option<string?>("-j", "--json")
        {
            Description = "Write each level file's objects as JSON into this directory",
        };
        var gridOption = new Option<string?>("-g", "--grid")
        {
            Description = "Write each level's 512x512 walk grid as a PNG into this directory",
        };
        var verboseOption = new Option<bool>("-v", "--verbose")
        {
            Description = "List every object rather than a census",
        };

        var command = new Command("entity", "Read generation-4 level files, class descriptions and scripts");
        command.Arguments.Add(inputArgument);
        command.Options.Add(outputOption);
        command.Options.Add(jsonOption);
        command.Options.Add(gridOption);
        command.Options.Add(verboseOption);

        command.SetAction((parseResult, cancellationToken) => Task.FromResult(Execute(
            parseResult.GetValue(inputArgument)!,
            parseResult.GetValue(outputOption),
            parseResult.GetValue(jsonOption),
            parseResult.GetValue(gridOption),
            parseResult.GetValue(verboseOption),
            cancellationToken)));

        return command;
    }

    internal static int Execute(
        string input,
        string? output,
        string? json,
        string? grid,
        bool verbose,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!Directory.Exists(input) && !File.Exists(input))
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] Not found: {Markup.Escape(input)}");
            return 1;
        }

        var run = new EntityRun(input, output, json, grid, verbose);
        foreach (var file in Inputs(input))
        {
            cancellationToken.ThrowIfCancellationRequested();
            run.Read(file);
        }

        run.Report();
        return run.Failed > 0 ? 1 : 0;
    }

    private static string[] Inputs(string input)
    {
        if (!Directory.Exists(input))
        {
            return [input];
        }

        return
        [
            .. Gen4Catalog.Levelfiles(input)
                .Concat(Gen4Catalog.Defs(input))
                .Concat(Gen4Catalog.Scripts(input))
                .Order(StringComparer.OrdinalIgnoreCase),
        ];
    }

    /// <summary>One invocation's counters and writers, mirroring <c>SceneCommand.SceneRun</c>.</summary>
    private sealed class EntityRun(string input, string? output, string? json, string? grid, bool verbose)
    {
        public int Failed { get; private set; }

        private int Levels { get; set; }

        private int LevelsComplete { get; set; }

        private int Objects { get; set; }

        private int Properties { get; set; }

        private int Defs { get; set; }

        private int Scripts { get; set; }

        private int Prose { get; set; }

        private int EmptyScripts { get; set; }

        public void Read(string file)
        {
            byte[] data;
            try
            {
                data = File.ReadAllBytes(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AnsiConsole.MarkupLine($"[red]Error:[/] {Markup.Escape(ex.Message)}");
                Failed++;
                return;
            }

            var extension = Path.GetExtension(file);
            if (string.Equals(extension, ".def", StringComparison.OrdinalIgnoreCase))
            {
                ReadDef(data, file);
            }
            else if (string.Equals(extension, ".txt", StringComparison.OrdinalIgnoreCase))
            {
                ReadScript(data, file);
            }
            else if (LevelFile.IsLevelFile(data))
            {
                ReadLevel(data, file);
            }
        }

        public void Report()
        {
            if (Levels > 0)
            {
                AnsiConsole.MarkupLine(
                    $"[green]{Levels}[/] level file(s), [green]{LevelsComplete}[/] consuming every byte, " +
                    $"[green]{Objects}[/] object(s), [green]{Properties}[/] propertie(s)");
            }

            if (Defs > 0)
            {
                AnsiConsole.MarkupLine($"[green]{Defs}[/] class description(s)");
            }

            if (Scripts + Prose + EmptyScripts > 0)
            {
                AnsiConsole.MarkupLine(
                    $"[green]{Scripts}[/] script(s), [grey]{Prose}[/] prose, [grey]{EmptyScripts}[/] empty");
            }

            if (Levels > LevelsComplete)
            {
                AnsiConsole.MarkupLine(
                    $"[yellow]{Levels - LevelsComplete}[/] level file(s) stopped short — an object class " +
                    $"with no tail the reader knows");
            }
        }

        private void ReadLevel(byte[] data, string file)
        {
            LevelDocument level;
            try
            {
                level = LevelFile.Parse(data, Path.GetFileName(file));
            }
            catch (InvalidDataException ex)
            {
                AnsiConsole.MarkupLine(
                    $"[red]Error:[/] {Markup.Escape(Path.GetFileName(file))}: {Markup.Escape(ex.Message)}");
                Failed++;
                return;
            }

            Levels++;
            Objects += level.Objects.Count;
            Properties += level.Objects.Sum(o => o.Properties.Count);
            if (level.IsComplete)
            {
                LevelsComplete++;
            }

            if (verbose)
            {
                AnsiConsole.MarkupLine(
                    $"[green]{Markup.Escape(level.Name)}[/] [grey]{level.Objects.Count} object(s), " +
                    $"{level.BytesConsumed} of {level.Length} byte(s), " +
                    $"walk grid {(level.HasWalkGrid ? "marked" : "empty")}[/]");
                foreach (var entity in level.Objects)
                {
                    AnsiConsole.MarkupLine(
                        $"  [grey]{entity.Offset,8}[/] {Markup.Escape(entity.Code)} " +
                        $"[grey]{entity.Properties.Count} prop(s), tail {entity.TailLength}[/] " +
                        $"{Markup.Escape(entity.Name)}");
                }
            }

            if (output is not null)
            {
                Write(Destination(file, output, ".txt"), LevelText(level));
            }

            if (json is not null)
            {
                Write(Destination(file, json, ".json"), LevelJson(level).ToJsonString(JsonOptions));
            }

            if (grid is not null && level.HasWalkGrid)
            {
                WriteGrid(level, file);
            }
        }

        private void ReadDef(byte[] data, string file)
        {
            var def = DefFile.Parse(data, Path.GetFileName(file));
            Defs++;

            if (verbose)
            {
                AnsiConsole.MarkupLine(
                    $"[green]{Markup.Escape(def.Name)}[/] [grey]{def.Resolved.Count} key(s)[/]");
            }

            if (output is not null)
            {
                var builder = new StringBuilder();
                foreach (var (key, value) in def.Resolved)
                {
                    builder.Append(key).Append('=').Append(value).Append('\n');
                }

                Write(Destination(file, output, ".def.txt"), builder.ToString());
            }
        }

        private void ReadScript(byte[] data, string file)
        {
            var text = Windows1252.GetString(data);
            var script = Gen4ScriptFile.ParseText(text, Path.GetFileName(file));

            if (script.IsEmpty)
            {
                EmptyScripts++;
            }
            else if (Gen4ScriptFile.IsScript(text))
            {
                Scripts++;
            }
            else
            {
                Prose++;
                return;
            }

            if (verbose && !script.IsEmpty)
            {
                AnsiConsole.MarkupLine(
                    $"[green]{Markup.Escape(script.Name)}[/] [grey]{script.Lines.Count} line(s)[/]");
            }

            if (output is not null && !script.IsEmpty)
            {
                var builder = new StringBuilder();
                foreach (var line in script.Lines)
                {
                    builder.Append(line.Raw).Append('\n');
                }

                Write(Destination(file, output, ".script.txt"), builder.ToString());
            }
        }

        private void WriteGrid(LevelDocument level, string file)
        {
            var rgba = new byte[LevelDocument.WalkGridBytes * 4];
            for (var i = 0; i < level.WalkGrid.Length; i++)
            {
                var (r, g, b) = Palette(level.WalkGrid[i]);
                rgba[(i * 4) + 0] = r;
                rgba[(i * 4) + 1] = g;
                rgba[(i * 4) + 2] = b;
                rgba[(i * 4) + 3] = level.WalkGrid[i] == 0 ? (byte)0 : (byte)255;
            }

            var destination = Destination(file, grid!, ".png");
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            ImageWriter.WritePng(destination, LevelDocument.WalkGridSide, LevelDocument.WalkGridSide, rgba);
        }

        private static (byte R, byte G, byte B) Palette(byte cell) => cell switch
        {
            1 => (0x4C, 0xAF, 0x50),
            2 => (0xFF, 0xC1, 0x07),
            3 => (0xF4, 0x43, 0x36),
            4 => (0x21, 0x96, 0xF3),
            _ => (0x00, 0x00, 0x00),
        };

        private static string LevelText(LevelDocument level)
        {
            var builder = new StringBuilder();
            builder.Append("# ").Append(level.Name)
                .Append(", version ").Append(level.Version)
                .Append(", ").Append(level.BytesConsumed).Append(" of ").Append(level.Length).Append(" byte(s)\n");
            builder.Append("offset\tcode\tclass\tname\ttail\tanim\tprops\n");
            foreach (var entity in level.Objects)
            {
                builder.Append(entity.Offset).Append('\t')
                    .Append(entity.Code).Append('\t')
                    .Append(entity.ClassName).Append('\t')
                    .Append(entity.Name).Append('\t')
                    .Append(entity.TailLength).Append('\t')
                    .Append(entity.AnimCount).Append('\t')
                    .Append(entity.Properties.Count).Append('\n');
            }

            return builder.ToString();
        }

        private static JsonObject LevelJson(LevelDocument level)
        {
            var objects = new JsonArray();
            foreach (var entity in level.Objects)
            {
                var properties = new JsonObject();
                foreach (var (key, value) in entity.Properties)
                {
                    properties[key] = value;   // last-wins, as JSON keys are unique
                }

                objects.Add(new JsonObject
                {
                    ["offset"] = entity.Offset,
                    ["code"] = entity.Code,
                    ["class"] = entity.ClassName,
                    ["name"] = entity.Name,
                    ["tail"] = entity.TailLength,
                    ["animCount"] = entity.AnimCount,
                    ["properties"] = properties,
                });
            }

            return new JsonObject
            {
                ["name"] = level.Name,
                ["version"] = level.Version,
                ["complete"] = level.IsComplete,
                ["hasWalkGrid"] = level.HasWalkGrid,
                ["objects"] = objects,
            };
        }

        private static void Write(string destination, string content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.WriteAllText(destination, content);
        }

        private string Destination(string file, string root, string extension)
        {
            var relative = Directory.Exists(input)
                ? Path.GetRelativePath(input, file)
                : Path.GetFileName(file);
            return ArchiveExtractionPath.Resolve(root, Path.ChangeExtension(relative, extension));
        }
    }
}
