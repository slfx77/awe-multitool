using System.CommandLine;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Scene;
using AweMultitool.Core.Operations;
using Spectre.Console;

namespace AweMultitool.CLI;

/// <summary>Reads the scene files of the two generations that have them.</summary>
public static class SceneCommand
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static Command Create()
    {
        var inputArgument = new Argument<string>("input")
        {
            Description = "A scene file, a chapter index, or a directory of them"
        };
        var outputOption = new Option<string?>("-o", "--output")
        {
            Description = "Write each scene's records as text into this directory"
        };
        var jsonOption = new Option<string?>("-j", "--json")
        {
            Description = "Write each scene as JSON into this directory"
        };
        var gridOption = new Option<string?>("-g", "--grid")
        {
            Description = "Write each walk grid and minigame tile map as a PNG into this directory"
        };
        var renderOption = new Option<string?>("-r", "--render")
        {
            Description = "Composite each room to a PNG in this directory. Wants the install root"
        };
        var smallestFrontOption = new Option<bool>("--depth-smallest-front")
        {
            Description =
                "Read the depth key the other way round, with the smallest value nearest the camera"
        };
        var verboseOption = new Option<bool>("-v", "--verbose")
        {
            Description = "List every record rather than a census"
        };

        var command = new Command("scene", "Read scene files and chapter indexes");
        command.Arguments.Add(inputArgument);
        command.Options.Add(outputOption);
        command.Options.Add(jsonOption);
        command.Options.Add(gridOption);
        command.Options.Add(renderOption);
        command.Options.Add(smallestFrontOption);
        command.Options.Add(verboseOption);

        command.SetAction((parseResult, cancellationToken) => Task.FromResult(Execute(
            parseResult.GetValue(inputArgument)!,
            parseResult.GetValue(outputOption),
            parseResult.GetValue(jsonOption),
            parseResult.GetValue(gridOption),
            parseResult.GetValue(renderOption),
            parseResult.GetValue(smallestFrontOption),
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
        return Execute(input, output, json, grid, null, false, verbose, cancellationToken);
    }

    internal static int Execute(
        string input,
        string? output,
        string? json,
        string? grid,
        string? render,
        bool smallestInFront,
        bool verbose,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!Directory.Exists(input) && !File.Exists(input))
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] Not found: {Markup.Escape(input)}");
            return 1;
        }

        var run = new SceneRun(input, output, json, grid, render, smallestInFront, verbose);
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
            .. SceneCatalog.Scan(input).Select(entry => entry.Path)
                .Concat(SceneCatalog.ScanChapters(input))
                .Order(StringComparer.OrdinalIgnoreCase)
        ];
    }

    /// <summary>
    ///     One invocation's counters and writers. A class rather than a pile of <c>ref</c> parameters,
    ///     because the census tracks eight things at once.
    /// </summary>
    private sealed class SceneRun(
        string input,
        string? output,
        string? json,
        string? grid,
        string? render,
        bool smallestInFront,
        bool verbose)
    {
        private readonly Dictionary<string, int> _codes = new(StringComparer.Ordinal);
        private readonly Lazy<string> _installRoot = new(() => InstallRootOf(input));

        public int Failed { get; private set; }

        private int Scenes { get; set; }

        private int Complete { get; set; }

        private int Records { get; set; }

        private int Chapters { get; set; }

        private int ChapterScenes { get; set; }

        private int Grids { get; set; }

        private int TileMaps { get; set; }

        private int Rendered { get; set; }

        private int LayersDrawn { get; set; }

        private int LayersMissing { get; set; }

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

            if (ChapterIndex.IsChapterIndex(data) && !SceneFile.IsScene(data))
            {
                ReadChapter(data, file);
                return;
            }

            ReadScene(data, file);
        }

        public void Report()
        {
            if (Scenes > 0)
            {
                AnsiConsole.MarkupLine(
                    $"[green]{Scenes}[/] scene(s), [green]{Complete}[/] consuming every byte, " +
                    $"[green]{Records}[/] record(s)");
            }

            if (Chapters > 0)
            {
                AnsiConsole.MarkupLine(
                    $"[green]{Chapters}[/] chapter index(es), [green]{ChapterScenes}[/] entry(s)");
            }

            if (Grids + TileMaps > 0)
            {
                AnsiConsole.MarkupLine(
                    $"[green]{Grids}[/] walk grid(s), [green]{TileMaps}[/] minigame tile map(s)");
            }

            if (Rendered > 0)
            {
                AnsiConsole.MarkupLine(
                    $"[green]{Rendered}[/] room(s) composited, [green]{LayersDrawn}[/] layer(s) drawn" +
                    (LayersMissing > 0 ? $", [yellow]{LayersMissing}[/] naming art that is not there" : ""));
            }

            if (Scenes > Complete)
            {
                AnsiConsole.MarkupLine(
                    $"[yellow]{Scenes - Complete}[/] scene(s) stopped short — a record class the " +
                    $"table has no length for");
            }

            if (verbose || _codes.Count == 0)
            {
                return;
            }

            AnsiConsole.MarkupLine($"[grey]{_codes.Count} distinct record code(s), most used:[/]");
            foreach (var (code, count) in _codes.OrderByDescending(c => c.Value).ThenBy(c => c.Key).Take(12))
            {
                AnsiConsole.MarkupLine($"  {Markup.Escape(code),-8} [grey]{count}[/]");
            }
        }

        private void ReadScene(byte[] data, string file)
        {
            SceneDocument scene;
            try
            {
                scene = SceneFile.Parse(data, Path.GetFileName(file));
            }
            catch (InvalidDataException ex)
            {
                AnsiConsole.MarkupLine(
                    $"[red]Error:[/] {Markup.Escape(Path.GetFileName(file))}: {Markup.Escape(ex.Message)}");
                Failed++;
                return;
            }

            Scenes++;
            Records += scene.Records.Count;
            if (scene.IsComplete)
            {
                Complete++;
            }

            foreach (var code in scene.Records.Select(record => record.Code))
            {
                _codes[code] = _codes.TryGetValue(code, out var count) ? count + 1 : 1;
            }

            if (verbose)
            {
                Describe(scene);
            }

            if (output is not null)
            {
                Write(Destination(file, output, ".txt"), Text(scene));
            }

            if (json is not null)
            {
                Write(Destination(file, json, ".json"), Json(scene).ToJsonString(JsonOptions));
            }

            if (grid is not null)
            {
                WriteGrids(scene, file);
            }

            if (render is not null)
            {
                RenderRoom(scene, file);
            }
        }

        /// <summary>Uses the common scene pipeline while preserving CLI depth options, destination rules and counters.</summary>
        /// <param name="scene">The already-parsed document used by the other requested CLI outputs.</param>
        /// <param name="file">The original input path used by the CLI relative output policy.</param>
        private void RenderRoom(SceneDocument scene, string file)
        {
            var root = _installRoot.Value;
            var entry = new SceneEntry
            {
                Path = file,
                Stem = Path.GetFileNameWithoutExtension(file),
                RelativePath = Path.GetRelativePath(root, file),
                Generation = scene.Generation,
                ArtContainer = ArtContainerFor(root, file)
            };

            var order = smallestInFront
                ? SceneDepthOrder.SmallestInFront
                : SceneDepthOrder.LargestInFront;

            var options = new SceneCompositorOptions { DepthOrder = order };
            var prepared = SceneComposition.Compose(entry, root, scene, options);
            var composite = prepared.Composite;
            if (!SceneExportOperation.HasDrawableArt(composite))
            {
                return;
            }

            Rendered++;
            LayersDrawn += composite.Drawn;
            LayersMissing += composite.MissingArt;

            var destination = Destination(file, render!, ".png");
            SceneExportOperation.Execute(new SceneExportRequest(
                entry, root, destination, options, prepared, requireDrawableArt: true));

            if (verbose)
            {
                var drawn = string.Join(", ", composite.Placements
                    .Where(placement => placement.Resolved)
                    .Select(placement => $"{placement.Body.Art}@{placement.Body.Depth:0}"));
                AnsiConsole.MarkupLine(
                    $"  [grey]rendered {composite.Image.Width}x{composite.Image.Height}, " +
                    $"{composite.Drawn} layer(s)" +
                    $"{(composite.MissingArt > 0 ? $", {composite.MissingArt} without art" : "")}[/]");
                AnsiConsole.MarkupLine($"  [grey]back to front: {Markup.Escape(drawn)}[/]");
            }
        }

        /// <summary>The <c>Sceneart</c> container beside a generation-2 scene, matched by stem.</summary>
        private static string? ArtContainerFor(string root, string scene)
        {
            var art = Directory.Exists(root)
                ? Directory.EnumerateDirectories(root).FirstOrDefault(directory => string.Equals(
                    Path.GetFileName(directory), "Sceneart", StringComparison.OrdinalIgnoreCase))
                : null;
            if (art is null)
            {
                return null;
            }

            var candidate = Path.Combine(art, Path.GetFileNameWithoutExtension(scene) + ".omt");
            return File.Exists(candidate) ? candidate : null;
        }

        /// <summary>
        ///     The installed payload root, which is what art paths are relative to.
        /// </summary>
        /// <remarks>
        ///     Walks up from what was opened, because pointing the verb at <c>DATA1/Scenes</c> is the
        ///     natural thing to do and the art lives one level above it — <c>Sceneart</c> is that
        ///     directory's sibling, and a generation-3 body's path starts at the payload root.
        /// </remarks>
        private static string InstallRootOf(string input)
        {
            var directory = Directory.Exists(input)
                ? new DirectoryInfo(input)
                : new FileInfo(input).Directory;

            for (var i = 0; i < 4 && directory is not null; i++, directory = directory.Parent)
            {
                if (directory.EnumerateDirectories().Any(child =>
                        child.Name.Equals("Sceneart", StringComparison.OrdinalIgnoreCase) ||
                        child.Name.Equals("Elements", StringComparison.OrdinalIgnoreCase)))
                {
                    return directory.FullName;
                }
            }

            return Directory.Exists(input) ? input : Path.GetDirectoryName(input) ?? input;
        }

        private void ReadChapter(byte[] data, string file)
        {
            ChapterIndex chapter;
            try
            {
                chapter = ChapterIndex.Parse(data, Path.GetFileName(file));
            }
            catch (InvalidDataException ex)
            {
                AnsiConsole.MarkupLine(
                    $"[red]Error:[/] {Markup.Escape(Path.GetFileName(file))}: {Markup.Escape(ex.Message)}");
                Failed++;
                return;
            }

            Chapters++;
            ChapterScenes += chapter.Scenes.Count;

            if (verbose)
            {
                AnsiConsole.MarkupLine(
                    $"[green]{Markup.Escape(chapter.Name)}[/] [grey]{chapter.Scenes.Count} scene(s)[/]");
                foreach (var entry in chapter.Scenes)
                {
                    AnsiConsole.MarkupLine(
                        $"  {(entry.IsStart ? "[yellow]start[/]" : "     ")} " +
                        $"{Markup.Escape(entry.Path)}");
                }
            }

            if (output is not null)
            {
                var builder = new StringBuilder();
                foreach (var entry in chapter.Scenes)
                {
                    builder.Append(entry.IsStart ? "start\t" : "\t").AppendLine(entry.Path);
                }

                Write(Destination(file, output, ".txt"), builder.ToString());
            }
        }

        private static void Describe(SceneDocument scene)
        {
            AnsiConsole.MarkupLine(
                $"[green]{Markup.Escape(scene.Name)}[/] [grey]generation {(int)scene.Generation}, " +
                $"{scene.Records.Count} record(s), {scene.BytesConsumed} of {scene.Length} byte(s)[/]");

            foreach (var record in scene.Records)
            {
                var blocks = record.ExtraBlocks > 0 ? $" +{record.ExtraBlocks} block(s)" : "";
                var trailing = record.TrailingLength > 0
                    ? $" +{record.TrailingLength} owner byte(s)"
                    : "";
                AnsiConsole.MarkupLine(
                    $"  [grey]{record.Offset,8}[/] {Markup.Escape(record.Code)} " +
                    $"[grey]v{record.Version} {record.Length}b{trailing}{blocks}[/] " +
                    Markup.Escape(record.Name));
            }
        }

        private static string Text(SceneDocument scene)
        {
            var builder = new StringBuilder();
            builder.Append("# ").Append(scene.Name)
                .Append(" generation ").Append((int)scene.Generation)
                .Append(", ").Append(scene.BytesConsumed).Append(" of ").Append(scene.Length)
                .Append(" byte(s)\n");

            if (scene.SelfPath.Length > 0)
            {
                builder.Append("# ").Append(scene.SelfPath).Append('\n');
            }

            builder.Append("offset\tcode\tversion\tlength\ttrailing\tblocks\tname\n");
            foreach (var record in scene.Records)
            {
                builder.Append(record.Offset).Append('\t')
                    .Append(record.Code).Append('\t')
                    .Append(record.Version).Append('\t')
                    .Append(record.Length).Append('\t')
                    .Append(record.TrailingLength).Append('\t')
                    .Append(record.ExtraBlocks).Append('\t')
                    .Append(record.Name).Append('\n');
            }

            return builder.ToString();
        }

        private static JsonObject Json(SceneDocument scene)
        {
            var records = new JsonArray();
            foreach (var record in scene.Records)
            {
                var entry = new JsonObject
                {
                    ["offset"] = record.Offset,
                    ["code"] = record.Code,
                    ["version"] = record.Version,
                    ["length"] = record.Length,
                    ["trailingLength"] = record.TrailingLength,
                    ["extraBlocks"] = record.ExtraBlocks,
                    ["name"] = record.Name
                };

                if (SceneBody.TryParse(record) is { } body)
                {
                    entry["x"] = body.X;
                    entry["y"] = body.Y;
                    entry["depth"] = body.Depth;
                }

                records.Add(entry);
            }

            return new JsonObject
            {
                ["name"] = scene.Name,
                ["generation"] = (int)scene.Generation,
                ["selfPath"] = scene.SelfPath,
                ["bytesConsumed"] = scene.BytesConsumed,
                ["length"] = scene.Length,
                ["complete"] = scene.IsComplete,
                ["records"] = records
            };
        }

        private void WriteGrids(SceneDocument scene, string file)
        {
            var stem = Path.GetFileNameWithoutExtension(file);
            var directory = Path.GetDirectoryName(Destination(file, grid!, ".png"))!;
            var index = 0;

            foreach (var record in scene.Records)
            {
                if (string.Equals(record.Code, "GRID", StringComparison.Ordinal))
                {
                    WriteWalkGrid(record, directory, stem, ref index);
                }
                else if (SceneTileMap.TryParse(record) is { } map)
                {
                    TileMaps++;
                    WritePng(
                        Path.Combine(directory, $"{stem}.tilemap.png"),
                        map.Width, map.Height, map.Cells);
                }
            }
        }

        private void WriteWalkGrid(SceneRecord record, string directory, string stem, ref int index)
        {
            SceneWalkGrid parsed;
            try
            {
                parsed = SceneWalkGrid.Parse(record);
            }
            catch (InvalidDataException)
            {
                return;
            }

            // The second grid in every generation-2 scene is the unauthored default, and writing
            // 394 copies of the same four-by-four square of zeroes helps nobody.
            if (parsed.IsDefault)
            {
                return;
            }

            Grids++;
            WritePng(
                Path.Combine(directory, $"{stem}.grid{index++}.png"),
                parsed.Side, parsed.Side, parsed.Cells);
        }

        /// <summary>
        ///     One cell to one pixel, in the four colours the cell values take. Written at the grid's
        ///     own size so the pixels are the data; a viewer can scale it.
        /// </summary>
        private static void WritePng(string path, int width, int height, IReadOnlyList<byte> cells)
        {
            var rgba = new byte[width * height * 4];
            for (var i = 0; i < cells.Count && i < width * height; i++)
            {
                var (r, g, b) = Palette(cells[i]);
                rgba[i * 4 + 0] = r;
                rgba[i * 4 + 1] = g;
                rgba[i * 4 + 2] = b;
                rgba[i * 4 + 3] = cells[i] == 0 ? (byte)0 : (byte)255;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            ImageWriter.WritePng(path, width, height, rgba);
        }

        private static (byte R, byte G, byte B) Palette(byte cell)
        {
            return cell switch
            {
                1 => (0x4C, 0xAF, 0x50),
                2 => (0xFF, 0xC1, 0x07),
                3 => (0xF4, 0x43, 0x36),
                4 => (0x21, 0x96, 0xF3),
                _ => (0x00, 0x00, 0x00)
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
