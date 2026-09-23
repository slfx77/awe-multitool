using System.Globalization;
using AweMultitool.Core.Formats.Level;

namespace AweMultitool.Core.CommandLine;

/// <summary>Describes the opt-in native Models or Levels route without changing existing CLI verbs or capture commands.</summary>
internal sealed record ViewerParityOptions(string SourcePath, string ReportPath,
    bool AnimateOwnAnimation = false, string? AnimationPath = null, int? ShapeId = null,
    LevelAssemblyOptions? LevelOptions = null, string? ScenarioName = null)
{
    /// <summary>Parses an explicit model or GLB, Granny clip, OMT shape or Levels selection and a fresh JSONL report destination.</summary>
    /// <param name="args">Source/report arguments followed by model selection or explicit --levels assembly options.</param>
    /// <returns>Absolute paths suitable for the Windows-only interactive route; no source is read here.</returns>
    /// <exception cref="ArgumentException">Options are missing, duplicated, incompatible or target an input as the report.</exception>
    internal static ViewerParityOptions Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        const string usage = "Usage: --viewer-parity source.ase|source.grn|source.gr2|source.omt|source.glb --report fresh-report.jsonl [--animate | --animation clip.grn|clip.gr2 | --shape-id chunk-id | --levels [--shape-id chunk-id | --scenario name] [--no-entities] [--no-sky] [--collision] [--icons] [--story 0-550]]";
        if (args.Length < 4 || args[0] != "--viewer-parity" || args[2] != "--report" ||
            string.IsNullOrWhiteSpace(args[1]) || string.IsNullOrWhiteSpace(args[3]))
            throw new ArgumentException(usage);
        var extension = Path.GetExtension(args[1]);
        var ase = extension.Equals(".ase", StringComparison.OrdinalIgnoreCase);
        var omt = extension.Equals(".omt", StringComparison.OrdinalIgnoreCase);
        var glb = extension.Equals(".glb", StringComparison.OrdinalIgnoreCase);
        if (!ase && !omt && !glb && !extension.Equals(".grn", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".gr2", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException(usage);
        var animate = false;
        string? animation = null;
        int? shapeId = null;
        LevelAssemblyOptions? levelOptions = null;
        string? scenarioName = null;
        if (omt && args.Skip(4).Contains("--levels", StringComparer.Ordinal))
        {
            levelOptions = ParseLevels(args, out shapeId, out scenarioName);
        }
        else if (omt)
        {
            if (args.Length != 6 || args[4] != "--shape-id" || !int.TryParse(args[5],
                    System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
                throw new ArgumentException("OMT preview requires an explicit --shape-id chunk-id.");
            shapeId = parsed;
        }
        else if (args.Length != 4)
        {
            if (ase) throw new ArgumentException("ASE animations are selected by their source file.");
            if (glb) throw new ArgumentException("GLB scenes and embedded animations use the native viewer; game-source options do not apply.");
            if (args.Length == 5 && args[4] == "--animate") animate = true;
            else if (args.Length == 6 && args[4] == "--animation" && !string.IsNullOrWhiteSpace(args[5]))
                animation = Path.GetFullPath(args[5]);
            else throw new ArgumentException(usage);
        }
        var source = Path.GetFullPath(args[1]);
        var report = Path.GetFullPath(args[3]);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (string.Equals(source, report, comparison) || string.Equals(animation, report, comparison))
            throw new ArgumentException("The report destination must differ from every input.");
        return new ViewerParityOptions(source, report, animate, animation, shapeId, levelOptions, scenarioName);
    }

    /// <summary>Reads Levels-only options without guessing a shape or scenario from the input name.</summary>
    /// <param name="args">The complete diagnostic invocation with a required --levels flag in its option tail.</param>
    /// <param name="shapeId">The optional exact prop chunk identity.</param>
    /// <param name="scenarioName">The optional explicit scenario name, retaining the caller's spelling.</param>
    /// <returns>The same assembly defaults used by ordinary Levels navigation, with only requested overrides.</returns>
    /// <exception cref="ArgumentException">An option is repeated, unknown, malformed or irrelevant to a selected prop.</exception>
    private static LevelAssemblyOptions ParseLevels(string[] args, out int? shapeId, out string? scenarioName)
    {
        shapeId = null;
        scenarioName = null;
        var options = new LevelAssemblyOptions();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 4; index < args.Length; index++)
        {
            var option = args[index];
            if (!seen.Add(option)) throw new ArgumentException($"Duplicate Levels option: {option}.");
            switch (option)
            {
                case "--levels": break;
                case "--collision": options = options with { IncludeCollision = true }; break;
                case "--no-entities": options = options with { IncludeSprites = false, IncludeEntityMeshes = false }; break;
                case "--no-sky": options = options with { IncludeSky = false }; break;
                case "--icons": options = options with { IncludeEditorIcons = true }; break;
                case "--story":
                    var story = IntegerValue(args, ref index, option);
                    if (story is < 0 or > 550) throw new ArgumentException("--story must be between 0 and 550.");
                    options = options with { StoryProgress = story };
                    break;
                case "--shape-id":
                    shapeId = IntegerValue(args, ref index, option);
                    if (shapeId < 0) throw new ArgumentException("--shape-id must be non-negative.");
                    break;
                case "--scenario": scenarioName = Value(args, ref index, option); break;
                default: throw new ArgumentException($"Unknown Levels option: {option}.");
            }
        }
        if (shapeId is not null && (scenarioName is not null || !options.IncludeSprites || !options.IncludeSky ||
                                   options.IncludeEditorIcons || options.StoryProgress is not null))
            throw new ArgumentException("--scenario, --no-entities, --no-sky, --icons and --story apply to assembled levels, not an OMT --shape-id.");
        return options;
    }

    /// <summary>Consumes an invariant integer without accepting a flag as a missing value.</summary>
    /// <param name="args">The complete argument vector.</param>
    /// <param name="index">The option position, advanced to its value.</param>
    /// <param name="option">The option named in a validation failure.</param>
    /// <returns>The exact signed integer before option-specific range validation.</returns>
    /// <exception cref="ArgumentException">The next argument is absent or is not an invariant integer.</exception>
    private static int IntegerValue(string[] args, ref int index, string option)
    {
        var text = Value(args, ref index, option);
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            throw new ArgumentException($"{option} requires an integer value.");
        return value;
    }

    /// <summary>Consumes one nonempty option value, rejecting another flag in its place.</summary>
    /// <param name="args">The complete argument vector.</param>
    /// <param name="index">The option position, advanced to its value.</param>
    /// <param name="option">The option named in a validation failure.</param>
    /// <returns>The original value without trimming or rewriting its identity.</returns>
    /// <exception cref="ArgumentException">The option has no usable value.</exception>
    private static string Value(string[] args, ref int index, string option)
    {
        if (++index >= args.Length || string.IsNullOrWhiteSpace(args[index]) || args[index].StartsWith("--", StringComparison.Ordinal))
            throw new ArgumentException($"{option} requires a value.");
        return args[index];
    }
}
