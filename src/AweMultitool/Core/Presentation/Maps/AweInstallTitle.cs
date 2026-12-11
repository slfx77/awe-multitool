using System.Reflection.PortableExecutable;

namespace AweMultitool.Core.Presentation.Maps;

/// <summary>Recognizes supported PC installs by their original executable name and Windows PE header.</summary>
internal static class AweInstallTitle
{
    private static readonly Dictionary<string, string> Titles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Neutron.exe"] = "Jimmy Neutron: Boy Genius",
        ["Neutron2.exe"] = "Jimmy Neutron vs. Jimmy Negatron",
        ["sb2.exe"] = "SpongeBob: Employee of the Month",
        ["sb3.exe"] = "SpongeBob: Battle for Bikini Bottom",
        ["Scooby.exe"] = "Scooby-Doo 2: Monsters Unleashed",
        ["sb4.exe"] = "The SpongeBob SquarePants Movie",
        ["sb_lcp.exe"] = "SpongeBob: Lights, Camera, Pants!",
        ["SB6.exe"] = "SpongeBob: Nighty Nightmare"
    };

    internal static string? Detect(string root, CancellationToken token)
    {
        string? detected = null;
        try
        {
            foreach (var path in Directory.EnumerateFiles(root, "*.exe",
                         new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive, IgnoreInaccessible = true }))
            {
                token.ThrowIfCancellationRequested();
                if (!Titles.TryGetValue(Path.GetFileName(path), out var title) || !IsWindowsExecutable(path)) continue;
                if (detected is not null && !StringComparer.Ordinal.Equals(detected, title)) return null;
                detected = title;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        return detected;
    }

    private static bool IsWindowsExecutable(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            using var reader = new PEReader(file);
            return reader.PEHeaders.PEHeader is not null && reader.PEHeaders.IsExe;
        }
        catch (Exception error) when (error is BadImageFormatException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
