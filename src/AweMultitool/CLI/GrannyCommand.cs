using System.CommandLine;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Spectre.Console;

namespace AweMultitool.CLI;

/// <summary>Reads the Granny 1 models and exports them as skinned glTF.</summary>
public static class GrannyCommand
{
    public static Command Create()
    {
        var inputArgument = new Argument<string>("input")
        {
            Description = "A .grn model or a directory of them",
        };
        var outputOption = new Option<string?>("-o", "--output")
        {
            Description = "Write each model as a skinned .glb into this directory",
        };
        var animateOption = new Option<bool>("-a", "--animate")
        {
            Description = "Attach each model's sibling animation clips, retargeted onto its skeleton",
        };
        var verboseOption = new Option<bool>("-v", "--verbose")
        {
            Description = "List every model rather than a census",
        };

        var command = new Command("granny", "Read Granny 1 models and export them as skinned glTF");
        command.Arguments.Add(inputArgument);
        command.Options.Add(outputOption);
        command.Options.Add(animateOption);
        command.Options.Add(verboseOption);

        command.SetAction((parseResult, cancellationToken) => Task.FromResult(Execute(
            parseResult.GetValue(inputArgument)!,
            parseResult.GetValue(outputOption),
            parseResult.GetValue(animateOption),
            parseResult.GetValue(verboseOption),
            cancellationToken)));

        return command;
    }

    internal static int Execute(string input, string? output, bool verbose, CancellationToken cancellationToken = default) =>
        Execute(input, output, animate: false, verbose, cancellationToken);

    internal static int Execute(
        string input, string? output, bool animate, bool verbose, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!Directory.Exists(input) && !File.Exists(input))
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] Not found: {Markup.Escape(input)}");
            return 1;
        }

        var files = Inputs(input);
        var library = new GrannyTextureLibrary(InstallRootOf(input));
        var models = 0;
        var meshes = 0;
        var textured = 0;
        var animated = 0;
        var exported = 0;
        var triangles = 0;
        var failed = 0;

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // One malformed model must not abort a whole-folder run, so every failure — a bad parse,
            // a build that throws, or an export the glTF layer rejects — is reported and skipped.
            try
            {
                var grn = GrannyFile.Parse(File.ReadAllBytes(file), Path.GetFileName(file));
                var document = GrnModelBuilder.Build(
                    grn, Path.GetFileNameWithoutExtension(file), name => library.Resolve(file, name),
                    animate ? SiblingAnimations(file) : null);
                if (document is null)
                {
                    continue;   // an animation-only file carries no mesh
                }

                models++;
                meshes += document.Meshes.Count;
                triangles += document.TriangleCount;
                if (document.Textures.Count > 0)
                {
                    textured++;
                }

                if (document.SkeletalAnimations.Count > 0)
                {
                    animated++;
                }

                if (verbose)
                {
                    AnsiConsole.MarkupLine(
                        $"[green]{Markup.Escape(document.Name)}[/] [grey]{document.Skins[0].JointNodeIndices.Length} bone(s), " +
                        $"{document.TriangleCount} triangle(s)[/]");
                }

                if (output is not null && GltfModelExporter.Save(document, output, document.Name).OutputPath is not null)
                {
                    exported++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                AnsiConsole.MarkupLine(
                    $"[red]Error:[/] {Markup.Escape(Path.GetFileName(file))}: {Markup.Escape(ex.Message)}");
                failed++;
            }
        }

        AnsiConsole.MarkupLine(
            $"[green]{models}[/] model(s), [green]{textured}[/] textured" +
            (animate ? $", [green]{animated}[/] animated" : "") +
            $", [green]{triangles}[/] triangle(s)" +
            (output is not null ? $", [green]{exported}[/] exported" : ""));
        return failed > 0 ? 1 : 0;
    }

    /// <summary>
    /// The animation clips that belong to a model — the sibling <c>.grn</c> files whose name starts
    /// with the same character prefix. Retargeting in the builder discards any that do not fit.
    /// </summary>
    private static readonly string[] RoleSuffixes = ["base", "_model", "model", "shadow", "nude"];

    private static List<(string Name, GrannyFile File)> SiblingAnimations(string modelPath)
    {
        var directory = Path.GetDirectoryName(modelPath);
        if (directory is null)
        {
            return [];
        }

        var stem = Path.GetFileNameWithoutExtension(modelPath);
        var prefix = CharacterPrefix(stem);
        if (prefix.Length < 3)
        {
            return [];
        }

        var clips = new List<(string Name, GrannyFile File)>();
        foreach (var sibling in Directory.EnumerateFiles(directory, "*.grn").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            var siblingStem = Path.GetFileNameWithoutExtension(sibling);
            if (string.Equals(siblingStem, stem, StringComparison.OrdinalIgnoreCase) ||
                !siblingStem.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                var grn = GrannyFile.Parse(File.ReadAllBytes(sibling), Path.GetFileName(sibling));
                // Only animation-carrying files (no mesh) are clips; a model is not another's animation.
                if (grn.Body?.FirstOfCode(0x1204) is not null && grn.Body.FirstOfCode(0x0601) is null)
                {
                    clips.Add((siblingStem, grn));
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                // A sibling that will not parse simply contributes no clip.
            }

            if (clips.Count >= 12)
            {
                break;
            }
        }

        return clips;
    }

    /// <summary>The character-name prefix of a model stem, dropping a trailing role word.</summary>
    private static string CharacterPrefix(string stem)
    {
        var suffix = RoleSuffixes.FirstOrDefault(s => stem.EndsWith(s, StringComparison.OrdinalIgnoreCase));
        return suffix is null ? stem : stem[..^suffix.Length].TrimEnd('_');
    }

    /// <summary>
    /// The installed payload root the loose textures are resolved against — the directory holding
    /// <c>png/</c> or <c>omt/</c>, found by walking up from what was opened.
    /// </summary>
    private static string InstallRootOf(string input)
    {
        var directory = Directory.Exists(input) ? new DirectoryInfo(input) : new FileInfo(input).Directory;
        for (var i = 0; i < 6 && directory is not null; i++, directory = directory.Parent)
        {
            if (directory.EnumerateDirectories().Any(child =>
                    child.Name.Equals("png", StringComparison.OrdinalIgnoreCase) ||
                    child.Name.Equals("omt", StringComparison.OrdinalIgnoreCase)))
            {
                return directory.FullName;
            }
        }

        return Directory.Exists(input) ? input : Path.GetDirectoryName(input) ?? input;
    }

    private static string[] Inputs(string input)
    {
        if (!Directory.Exists(input))
        {
            return [input];
        }

        var files = Directory.EnumerateFiles(input, "*", SearchOption.AllDirectories)
            .Where(file => string.Equals(Path.GetExtension(file), ".grn", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        return files;
    }
}
