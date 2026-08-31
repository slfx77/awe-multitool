using System.CommandLine;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Spectre.Console;

namespace AweMultitool.CLI;

/// <summary>Reads Granny 1 and Granny 2 models and exports them as glTF.</summary>
public static class GrannyCommand
{
    public static Command Create()
    {
        var inputArgument = new Argument<string>("input")
        {
            Description = "A .grn/.gr2 model or a directory of them",
        };
        var outputOption = new Option<string?>("-o", "--output")
        {
            Description = "Write each model as a .glb into this directory",
        };
        var animateOption = new Option<bool>("-a", "--animate")
        {
            Description = "Play a self-contained Granny 1 model's own animation",
        };
        var verboseOption = new Option<bool>("-v", "--verbose")
        {
            Description = "List every model rather than a census",
        };

        var command = new Command("granny", "Read Granny 1/2 models and export them as glTF");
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
                var data = File.ReadAllBytes(file);
                var name = Path.GetFileNameWithoutExtension(file);
                var document = Gr2Container.IsGranny2(data)
                    ? Gr2ModelBuilder.Build(
                        Gr2TypeTree.Parse(Gr2Container.Parse(data, Path.GetFileName(file))),
                        name,
                        textureName => library.Resolve(file, textureName, allowSiblingFallback: false))
                    : GrnModelBuilder.Build(
                        GrannyFile.Parse(data, Path.GetFileName(file)),
                        name,
                        textureName => library.Resolve(file, textureName),
                        animate);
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
                    var bones = document.Skins.Sum(skin => skin.JointNodeIndices.Length);
                    AnsiConsole.MarkupLine(
                        $"[green]{Markup.Escape(document.Name)}[/] [grey]{bones} bone(s), " +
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
            $"[green]{models}[/] model(s), [green]{meshes}[/] mesh(es), [green]{textured}[/] textured" +
            (animate ? $", [green]{animated}[/] animated" : "") +
            $", [green]{triangles}[/] triangle(s)" +
            (output is not null ? $", [green]{exported}[/] exported" : ""));
        return failed > 0 ? 1 : 0;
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

    internal static string[] Inputs(string input)
    {
        if (!Directory.Exists(input))
        {
            return [input];
        }

        var files = Directory.EnumerateFiles(input, "*", SearchOption.AllDirectories)
            .Where(file => Path.GetExtension(file) is { } extension &&
                (extension.Equals(".grn", StringComparison.OrdinalIgnoreCase) ||
                 extension.Equals(".gr2", StringComparison.OrdinalIgnoreCase)))
            .ToArray();
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        return files;
    }
}
