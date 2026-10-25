using System.Globalization;
using AweMultitool.Core.Localization;
using Slfx77.Multitool.Core.Localization;
using System.CommandLine;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Scene;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.IO;
using Spectre.Console;

namespace AweMultitool.CLI;

/// <summary>Reads the scene files of the two generations that have them.</summary>
public static class SceneCommand
{
    private static readonly IStringCatalog Strings = AppStrings.Create();

    public static Command Create()
    {
        var inputArgument = new Argument<string>("input")
        {
            Description = Strings.GetString("Cli.Scene.Input.Description")
        };
        var outputOption = new Option<string?>("-o", "--output")
        {
            Description = Strings.GetString("Cli.Scene.Output.Description")
        };
        var jsonOption = new Option<string?>("-j", "--json")
        {
            Description = Strings.GetString("Cli.Scene.Json.Description")
        };
        var gridOption = new Option<string?>("-g", "--grid")
        {
            Description = Strings.GetString("Cli.Scene.Grid.Description")
        };
        var renderOption = new Option<string?>("-r", "--render")
        {
            Description = Strings.GetString("Cli.Scene.Render.Description")
        };
        var smallestFrontOption = new Option<bool>("--depth-smallest-front")
        {
            Description =
                Strings.GetString("Cli.Scene.SmallestFront.Description")
        };
        var verboseOption = new Option<bool>("-v", "--verbose")
        {
            Description = Strings.GetString("Cli.Scene.Verbose.Description")
        };

        var command = new Command("scene", Strings.GetString("Cli.Scene.Description"));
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
            AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Scene.ErrorNotFound"), Markup.Escape(input)));
            return 1;
        }

        var run = new SceneRun(input, output, json, grid, render, smallestInFront, verbose);
        foreach (var file in Inputs(input, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            run.Read(file, cancellationToken);
        }

        run.Report();
        return run.Failed > 0 ? 1 : 0;
    }

    /// <summary>Discovers scene and chapter occurrences in the existing combined path order.</summary>
    /// <param name="input">An exact file or the root whose supported inputs are enumerated.</param>
    /// <param name="cancellationToken">Cancels both catalog walks before the command starts reading payloads.</param>
    /// <returns>The captured ordered input paths; an exact file remains a single occurrence.</returns>
    private static string[] Inputs(string input, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Directory.Exists(input))
        {
            return [input];
        }

        return
        [
            .. SceneCatalog.Scan(input, cancellationToken).Select(entry => entry.Path)
                .Concat(SceneCatalog.ScanChapters(input, cancellationToken))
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
            AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Scene.Error"), Markup.Escape(error.Message)));
            Failed++;
        }

        public void Report()
        {
            if (Scenes > 0)
            {
                AnsiConsole.MarkupLine(
                    string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Scene.SceneSConsumingEveryByteRecordS"), Scenes, Complete, Records));
            }

            if (Chapters > 0)
            {
                AnsiConsole.MarkupLine(
                    string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Scene.ChapterIndexEsEntryS"), Chapters, ChapterScenes));
            }

            if (Grids + TileMaps > 0)
            {
                AnsiConsole.MarkupLine(
                    string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Scene.WalkGridSMinigameTileMapS"), Grids, TileMaps));
            }

            if (Rendered > 0)
            {
                AnsiConsole.MarkupLine(
                    string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Scene.RoomSCompositedLayerSDrawn"), Rendered, LayersDrawn, (LayersMissing > 0 ? string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Scene.NamingArtThatIsNotThere"), LayersMissing) : "")));
            }

            if (Scenes > Complete)
            {
                AnsiConsole.MarkupLine(
                    string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Scene.SceneSStoppedShortARecordClass"), Scenes - Complete));
            }

            if (verbose || _codes.Count == 0)
            {
                return;
            }

            AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Scene.DistinctRecordCodeSMostUsed"), _codes.Count));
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
                    string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Scene.Error2"), Markup.Escape(Path.GetFileName(file)), Markup.Escape(ex.Message)));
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
                SceneRecordExportOperation.Execute(new SceneRecordExportRequest(
                    scene, Destination(file, output, ".txt")), cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (json is not null)
            {
                SceneRecordExportOperation.Execute(new SceneRecordExportRequest(
                    scene, Destination(file, json, ".json"), asJson: true), cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (grid is not null)
            {
                WriteGrids(scene, file, cancellationToken);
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
                    string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Scene.RenderedXLayerS"), composite.Image.Width, composite.Image.Height, composite.Drawn, (composite.MissingArt > 0 ? string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Scene.WithoutArt"), composite.MissingArt) : "")));
                AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Scene.BackToFront"), Markup.Escape(drawn)));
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
                    string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Scene.Error2"), Markup.Escape(Path.GetFileName(file)), Markup.Escape(ex.Message)));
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
                    string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Scene.SceneS"), Markup.Escape(chapter.Name), chapter.Scenes.Count));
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
                SceneRecordExportOperation.Execute(new SceneRecordExportRequest(
                    chapter, Destination(file, output, ".txt")), cancellationToken);
            }
        }

        private static void Describe(SceneDocument scene)
        {
            AnsiConsole.MarkupLine(
                string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Scene.GenerationRecordSOfByteS"), Markup.Escape(scene.Name), (int)scene.Generation, scene.Records.Count, scene.BytesConsumed, scene.Length));

            foreach (var record in scene.Records)
            {
                var blocks = record.ExtraBlocks > 0 ? string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Scene.BlockS"), record.ExtraBlocks) : "";
                var trailing = record.TrailingLength > 0
                    ? string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Scene.OwnerByteS"), record.TrailingLength)
                    : "";
                AnsiConsole.MarkupLine(
                    $"  [grey]{record.Offset,8}[/] {Markup.Escape(record.Code)} " +
                    $"[grey]v{record.Version} {record.Length}b{trailing}{blocks}[/] " +
                    Markup.Escape(record.Name));
            }
        }

        /// <summary>Delegates authored grid export while retaining the command's source-relative layout and counters.</summary>
        /// <param name="scene">The scene retained until every grid read and write settles.</param>
        /// <param name="file">The original path used for relative output names.</param>
        /// <param name="cancellationToken">Cancellation between source records, pixel conversion and publication.</param>
        private void WriteGrids(SceneDocument scene, string file, CancellationToken cancellationToken)
        {
            var stem = Path.GetFileNameWithoutExtension(file);
            var directory = Path.GetDirectoryName(Destination(file, grid!, ".png"))!;
            AweOperations.ExportSceneGridsAsync(new SceneGridExportRequest(scene, directory, stem)
            {
                Attempting = kind =>
                {
                    if (kind == SceneGridExportKind.WalkGrid) Grids++;
                    else TileMaps++;
                }
            }, cancellationToken).GetAwaiter().GetResult();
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
