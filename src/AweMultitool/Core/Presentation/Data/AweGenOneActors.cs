// SPDX-License-Identifier: 0BSD
using System.Security.Cryptography;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Mesh.Ase;

namespace AweMultitool.Core.Presentation.Data;

/// <summary>Projects Generation 1 engine class bindings onto original art in one opened installation.</summary>
internal static class AweGenOneActors
{
    private const string BoyGeniusExecutable = "Neutron.exe";
    private const string NegatronExecutable = "Neutron2.exe";

    /// <summary>Supplies a cheap tab-availability hint. The retained catalog validates the actual entries on fill.</summary>
    internal static bool MayHaveActors(string folder)
    {
        var data = Path.Combine(folder, "DATA1");
        return LooksLikeInstallation(folder, folder) || LooksLikeInstallation(folder, data) ||
               LooksLikeInstallation(data, data);
    }

    private static bool LooksLikeInstallation(string executableFolder, string artFolder) =>
        (File.Exists(Path.Combine(executableFolder, BoyGeniusExecutable)) &&
         Directory.Exists(Path.Combine(artFolder, "ase"))) ||
        (File.Exists(Path.Combine(executableFolder, NegatronExecutable)) &&
         Directory.Exists(Path.Combine(artFolder, "grn")));

    /// <summary>Returns only cataloged artwork bound by the appropriate embedded engine table.</summary>
    internal static async Task<IReadOnlyList<AweGenOneActorArt>> ReadAsync(AssetBrowserCatalog catalog,
        CancellationToken token)
    {
        if (!catalog.IsFolder) return [];
        var files = catalog.Catalog.ToLookup(static entry => entry.Reference.Path, StringComparer.OrdinalIgnoreCase);
        var result = new List<AweGenOneActorArt>();
        foreach (var (executablePrefix, artPrefix) in new[] { ("", ""), ("", "DATA1/"), ("DATA1/", "DATA1/") })
        {
            token.ThrowIfCancellationRequested();
            if (FindFile(files, executablePrefix + NegatronExecutable) is { } sequelExecutable)
            {
                var classes = GamClassTable.ForGame(GamGame.JimmyNegatron);
                if (!await HasExactRevisionAsync(catalog, sequelExecutable, classes, token).ConfigureAwait(false)) continue;
                foreach (var entry in classes.Entries)
                {
                    token.ThrowIfCancellationRequested();
                    if (entry.Grn is { } mesh && entry.GrnFiles?.Contains(mesh, StringComparer.OrdinalIgnoreCase) == true &&
                        FindFile(files, artPrefix + "grn/" + mesh) is { Length: > 0 } art)
                        result.Add(new AweGenOneActorArt(entry.Class, entry.Code, art));
                }
            }
            else if (FindFile(files, executablePrefix + BoyGeniusExecutable) is { Length: > 0 })
            {
                var codes = GamClassTable.Default.Entries.ToLookup(static entry => entry.Class, StringComparer.Ordinal);
                foreach (var entry in AseClassTable.Default.Entries)
                {
                    token.ThrowIfCancellationRequested();
                    if (entry.Class.Length == 0 || entry.Source != "exe" ||
                        FindFile(files, artPrefix + "ase/" + entry.Ase) is not { Length: > 0 } art) continue;
                    var classCodes = string.Join(", ", codes[entry.Class].Select(static row => row.Code).Order(StringComparer.Ordinal));
                    result.Add(new AweGenOneActorArt(entry.Class, classCodes, art));
                }
            }
        }
        return Array.AsReadOnly(result.Distinct()
            .OrderBy(static row => row.EngineClass, StringComparer.Ordinal)
            .ThenBy(static row => row.Art.Reference.Path, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static row => row.ClassCode, StringComparer.Ordinal)
            .ToArray());
    }

    private static ArchiveCatalogEntry? FindFile(ILookup<string, ArchiveCatalogEntry> files, string path)
    {
        using var matches = files[path].GetEnumerator();
        if (!matches.MoveNext()) return null;
        var first = matches.Current;
        return matches.MoveNext() ? null : first;
    }

    private static async Task<bool> HasExactRevisionAsync(AssetBrowserCatalog catalog, ArchiveCatalogEntry executable,
        GamClassTable classes, CancellationToken token)
    {
        if (executable.Length != classes.ExecutableLength) return false;
        await using var original = await catalog.OpenReadAsync(executable.Reference, token).ConfigureAwait(false);
        if (original.Length != executable.Length) return false;
        var digest = await SHA256.HashDataAsync(original, token).ConfigureAwait(false);
        return string.Equals(Convert.ToHexString(digest), classes.ExecutableSha256, StringComparison.OrdinalIgnoreCase);
    }
}

internal sealed record AweGenOneActorArt(string EngineClass, string ClassCode, ArchiveCatalogEntry Art);
