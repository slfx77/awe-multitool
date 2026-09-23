using System.Security.Cryptography;
using AweMultitool.Core.Formats.Archives;
using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Core.Browsing;

/// <summary>Exports an explicitly captured record without overwriting existing or case-equivalent files.</summary>
public static class CabinetExportService
{
    /// <summary>Streams one original payload into an owned temporary file and commits its planned relative path atomically.</summary>
    /// <remarks>The caller retains a source lease and supplies an export token independent of later preview/source changes.</remarks>
    public static async Task<CabinetExportResult> ExportAsync(InstallShieldAssetSource source,
        AssetReference reference, string outputRoot, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        var entry = source.GetEntry(reference);
        var root = Path.GetFullPath(outputRoot);
        var destination = ArchiveExtractionPath.Resolve(root, entry.ExportPath);
        var directory = Path.GetDirectoryName(destination)!;
        EnsureDirectory(root, directory);
        RefuseExisting(destination);
        var temporary = Path.Combine(directory, ".awe-export-" + Guid.NewGuid().ToString("N") + ".tmp");
        await using var input = await source.OpenReadAsync(reference, cancellationToken).ConfigureAwait(false);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write,
            FileShare.None, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        try
        {
            long written = 0;
            await using (output)
            {
                var buffer = new byte[65536];
                int count;
                while ((count = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) != 0)
                {
                    written += count;
                    if (written > entry.Length) throw new InvalidDataException("Cabinet entry exceeded its declared decoded size.");
                    hash.AppendData(buffer, 0, count);
                    await output.WriteAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
                }
                if (written != entry.Length) throw new InvalidDataException("Cabinet entry ended before its declared decoded size.");
                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            cancellationToken.ThrowIfCancellationRequested();
            EnsureDirectory(root, directory);
            RefuseExisting(destination);
            File.Move(temporary, destination, overwrite: false);
            return new CabinetExportResult(reference.Path, entry.OriginalPath, destination, written,
                Convert.ToHexStringLower(hash.GetHashAndReset()));
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>Creates only descendant directories and rejects existing linked descendants before writing.</summary>
    private static void EnsureDirectory(string root, string directory)
    {
        Directory.CreateDirectory(root);
        var relative = Path.GetRelativePath(root, directory);
        var current = root;
        foreach (var segment in relative.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == ".") continue;
            if (segment == "..") throw new IOException("Archive export directory escaped the output root.");
            var aliases = Directory.EnumerateFileSystemEntries(current)
                .Where(path => StringComparer.OrdinalIgnoreCase.Equals(Path.GetFileName(path), segment)).ToArray();
            if (aliases.Any(path => !StringComparer.Ordinal.Equals(Path.GetFileName(path), segment)))
                throw new IOException("Archive export directory has a case-equivalent existing path: " + segment);
            current = Path.Combine(current, segment);
            if ((Directory.Exists(current) || File.Exists(current)) &&
                (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Archive export does not follow linked output descendants.");
            Directory.CreateDirectory(current);
        }
    }

    /// <summary>Protects existing entries using portable case-insensitive destination identity on every host.</summary>
    private static void RefuseExisting(string destination)
    {
        var name = Path.GetFileName(destination);
        if (Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(destination)!)
            .Any(path => StringComparer.OrdinalIgnoreCase.Equals(Path.GetFileName(path), name)))
            throw new IOException("Archive export destination already exists: " + destination);
    }
}
