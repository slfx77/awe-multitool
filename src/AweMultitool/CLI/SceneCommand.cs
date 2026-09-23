using System.CommandLine;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Scene;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.IO;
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

    /// <summary>Runs the existing scene command over ordered input occurrences with one shared cancellation lifetime.</summary>
    /// <param name="input">A scene, chapter or directory of supported sources.</param>
    /// <param name="output">Optional destination root for text output.</param>
    /// <param name="json">Optional destination root for scene JSON.</param>
    /// <param name="grid">Optional destination root for grid images.</param>
    /// <param name="render">Optional destination root for composited room images.</param>
    /// <param name="smallestInFront">Whether depth order places smaller values nearer the camera.</param>
    /// <param name="verbose">Whether to report individual records instead of only the census.</param>
    /// <param name="cancellationToken">Cancellation propagated through source reads and shared rendering operations.</param>
    /// <returns>The existing failed-input exit code, or zero when every source was accepted.</returns>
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
            run.Read(file, cancellationToken);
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

        /// <summary>Classifies and parses one opened source through bounded reads, preserving its file identity and diagnostics.</summary>
        /// <param name="file">The original input path used by diagnostics and output layout.</param>
        /// <param name="cancellationToken">Cancellation before opening and between bounded classification reads.</param>
        public void Read(string file, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RetainedReadOnlySource? source = null;
            try
            {
                Stream stream;
                try
                {
                    source = RetainedReadOnlySource.OpenFile(file);
                    stream = source.OpenRead(0, source.Length, cancellationToken);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    ReportReadFailure(ex);
                    return;
                }

                using (stream)
                {
                    bool isChapter;
                    try
                    {
                        isChapter = IsChapter(stream, cancellationToken);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        ReportReadFailure(ex);
                        return;
                    }

                    if (isChapter)
                    {
                        ReadChapter(stream, file, cancellationToken);
                        return;
                    }
                }

                // The classification cursor is closed before ownership moves to the scene parser.
                var sceneSource = source;
                source = null;
                ReadScene(sceneSource, file, cancellationToken);
            }
            finally
            {
                source?.Dispose();
            }
        }

        /// <summary>Preserves chapter-first classification while inspecting at most the scene's 266-byte opening.</summary>
        /// <param name="stream">The borrowed readable file stream at its original position.</param>
        /// <param name="cancellationToken">Cancellation between partial header reads.</param>
        /// <returns>Whether the exact chapter extent matches and the bounded opening is not a scene.</returns>
        /// <remarks>The incoming position is restored; neither classification retains the stream or its bytes.</remarks>
        private static bool IsChapter(Stream stream, CancellationToken cancellationToken)
        {
            if (!ChapterIndex.IsChapterIndex(stream, cancellationToken)) return false;
            var origin = stream.Position;
            try
            {
                Span<byte> header = stackalloc byte[266];
                var count = 0;
                while (count < header.Length)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var read = stream.Read(header[count..]);
                    if (read == 0) break;
                    count += read;
                }

                cancellationToken.ThrowIfCancellationRequested();
                return !SceneFile.IsScene(header[..count]);
            }
            finally
            {
                stream.Position = origin;
            }
        }

        /// <summary>Retains the command's existing unprefixed input I/O diagnostic and failed-file count.</summary>
        /// <param name="error">The original read or access failure.</param>
        private void ReportReadFailure(Exception error)
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] {Markup.Escape(error.Message)}");
            Failed++;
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

        /// <summary>Retains a scene source until every requested text, JSON, grid and room output has completed.</summary>
        /// <param name="source">The already classified source, transferred immediately to the parser even on failure or cancellation.</param>
        /// <param name="file">The original input path, including its diagnostic filename.</param>
        /// <param name="cancellationToken">Cancellation during parsing and between requested outputs.</param>
        /// <remarks>Only source parsing errors use per-file diagnostics; existing output failures keep their caller behavior.</remarks>
        private void ReadScene(RetainedReadOnlySource source, string file, CancellationToken cancellationToken)
        {
            SceneDocument scene;
            try
            {
                scene = SceneFile.OpenSource(source, Path.GetFileName(file), cancellationToken);
            }
            catch (InvalidDataException ex)
            {
                AnsiConsole.MarkupLine(
                    $"[red]Error:[/] {Markup.Escape(Path.GetFileName(file))}: {Markup.Escape(ex.Message)}");
                Failed++;
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ReportReadFailure(ex);
                return;
            }

            using var documentLifetime = scene;
            cancellationToken.ThrowIfCancellationRequested();
            Scenes++;
            Records += scene.Records.Count;
            if (scene.IsComplete)
            {
                Complete++;
            }

            foreach (var code in scene.Records.Select(record => record.Code))
            {
                cancellationToken.ThrowIfCancellationRequested();
                _codes[code] = _codes.TryGetValue(code, out var count) ? count + 1 : 1;
            }

            if (verbose)
            {
                Describe(scene);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (output is not null)
            {
                Write(Destination(file, output, ".txt"), Text(scene));
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (json is not null)
            {
                Write(Destination(file, json, ".json"), Json(scene).ToJsonString(JsonOptions));
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (grid is not null)
            {
                WriteGrids(scene, file);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (render is not null)
            {
                RenderRoom(scene, file, cancellationToken);
            }
        }

        /// <summary>Uses the common scene pipeline while preserving CLI depth options, destination rules and counters.</summary>
        /// <param name="scene">The already-parsed document used by the other requested CLI outputs.</param>
        /// <param name="file">The original input path used by the CLI relative output policy.</param>
        /// <param name="cancellationToken">The command lifetime forwarded to common composition and export.</param>
        private void RenderRoom(SceneDocument scene, string file, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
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
            var prepared = SceneComposition.Compose(entry, root, scene, options, cancellationToken);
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
                entry, root, destination, options, prepared, requireDrawableArt: true), cancellationToken);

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

        /// <summary>Reads owned chapter metadata from the borrowed source before producing the existing CLI output.</summary>
        /// <param name="stream">The classified chapter source, retained by the surrounding read scope.</param>
        /// <param name="file">The original path supplying the diagnostic filename and destination.</param>
        /// <param name="cancellationToken">Cancellation during parsing and between chapter entries.</param>
        private void ReadChapter(Stream stream, string file, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ChapterIndex chapter;
            try
            {
                chapter = ChapterIndex.Parse(stream, Path.GetFileName(file), cancellationToken);
            }
            catch (InvalidDataException ex)
            {
                AnsiConsole.MarkupLine(
                    $"[red]Error:[/] {Markup.Escape(Path.GetFileName(file))}: {Markup.Escape(ex.Message)}");
                Failed++;
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ReportReadFailure(ex);
                return;
            }

            cancellationToken.ThrowIfCancellationRequested();
            Chapters++;
            ChapterScenes += chapter.Scenes.Count;

            if (verbose)
            {
                AnsiConsole.MarkupLine(
                    $"[green]{Markup.Escape(chapter.Name)}[/] [grey]{chapter.Scenes.Count} scene(s)[/]");
                foreach (var entry in chapter.Scenes)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    AnsiConsole.MarkupLine(
                        $"  {(entry.IsStart ? "[yellow]start[/]" : "     ")} " +
                        $"{Markup.Escape(entry.Path)}");
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (output is not null)
            {
                var builder = new StringBuilder();
                foreach (var entry in chapter.Scenes)
                {
                    cancellationToken.ThrowIfCancellationRequested();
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
