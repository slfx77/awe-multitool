using AweMultitool.Core.BinaryIO;
using Slfx77.Multitool.Media.IO;

namespace AweMultitool.Core.Formats.Scene;

/// <summary>Reads dialogue speaker names from the Lights, Camera, Pants! cast interface scenes.</summary>
internal sealed class SceneCastCatalog(string root)
{
    private const int StringSlotSize = 256;
    private const int MaximumSceneBytes = 512 * 1024;
    private const string ModelSuffix = "_model.gr2";
    private readonly string _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
    private readonly Dictionary<string, IReadOnlyDictionary<string, string>?> _installNames =
        new(StringComparer.Ordinal);

    internal IReadOnlyDictionary<string, string>? NamesForTable(string tablePath, CancellationToken token)
    {
        if (!Path.GetExtension(tablePath).Equals(".sbt", StringComparison.OrdinalIgnoreCase))
            return null;

        var folder = Path.GetDirectoryName(Path.GetFullPath(tablePath));
        if (folder is null || !SourceRelativeFilePath.TryNormalize(Path.GetRelativePath(_root, tablePath), out _))
            return null;

        while (folder is not null)
        {
            token.ThrowIfCancellationRequested();
            if (!_installNames.TryGetValue(folder, out var names))
            {
                try
                {
                    names = ReadInstall(folder, token);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    names = null;
                }
                _installNames.Add(folder, names);
            }

            if (names is not null || Path.GetRelativePath(_root, folder) == ".") return names;
            folder = Path.GetDirectoryName(folder);
        }

        return null;
    }

    private static IReadOnlyDictionary<string, string>? ReadInstall(string folder, CancellationToken token)
    {
        var actors = Path.Combine(folder, "Elements", "Interface", "Actors");
        if (!Directory.Exists(actors)) return null;

        var primary = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var roles = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive };
        foreach (var file in Directory.EnumerateFiles(actors, "*.sb5", options))
        {
            token.ThrowIfCancellationRequested();
            var name = Path.GetFileNameWithoutExtension(file);
            if (name.Equals("cast", StringComparison.OrdinalIgnoreCase))
                ReadScene(file, primary, token);
            else if (name.StartsWith("actor", StringComparison.OrdinalIgnoreCase))
                ReadScene(file, roles, token);
        }

        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (code, name) in primary)
        {
            if (name is not null) names.Add(code, name);
        }

        foreach (var (code, name) in roles)
        {
            if (name is not null && !primary.ContainsKey(code)) names.Add(code, name);
        }

        return names;
    }

    private static void ReadScene(string file, Dictionary<string, string?> names, CancellationToken token)
    {
        try
        {
            var bytes = SourceFileRead.ReadAllBytes(file, MaximumSceneBytes, cancellationToken: token);
            using var scene = SceneFile.Parse(bytes, file, token);
            if (!scene.IsComplete || scene.Generation != SceneGeneration.Generation3) return;

            var records = scene.Records;
            for (var i = 0; i + 2 < records.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                var card = records[i];
                var model = records[i + 2];
                if (card is not { Code: "MOVI", Version: 40 } ||
                    records[i + 1] is not { Code: "SPRT", Version: 4 } ||
                    model is not { Code: "MOVI", Version: 2 })
                    continue;

                if (!SourceRelativeFilePath.TryNormalize(card.Name, out var cutout) ||
                    !cutout.StartsWith("Elements/Interface/Actors/Cutouts/", StringComparison.OrdinalIgnoreCase) ||
                    !SourceRelativeFilePath.TryNormalize(model.Name, out var modelPath) ||
                    !modelPath.StartsWith("Models/", StringComparison.OrdinalIgnoreCase))
                    continue;

                var modelFile = Path.GetFileName(modelPath);
                if (modelFile.Length <= ModelSuffix.Length ||
                    !modelFile.EndsWith(ModelSuffix, StringComparison.OrdinalIgnoreCase))
                    continue;

                // The cast card stores its label directly after the 256-byte cutout path.
                var labelOffset = SceneRecord.NameSlot + StringSlotSize;
                var data = card.Data.Span;
                if (data.Length < labelOffset + StringSlotSize) continue;
                var labelSlot = data.Slice(labelOffset, StringSlotSize);
                var end = labelSlot.IndexOf((byte)0);
                if (end <= 0) continue;
                var label = Windows1252.GetString(labelSlot[..end]).Trim();
                if (label.Length == 0 || label.Any(char.IsControl)) continue;

                var code = modelFile[..^ModelSuffix.Length];
                if (names.TryGetValue(code, out var previous) && !StringComparer.Ordinal.Equals(previous, label))
                    names[code] = null;
                else
                    names.TryAdd(code, label);
            }
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            // The original dialogue rows remain usable when their optional cast scene cannot be read.
        }
    }
}
