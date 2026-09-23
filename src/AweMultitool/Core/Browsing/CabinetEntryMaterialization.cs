using AweMultitool.Core.Formats.Archives;
using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Core.Browsing;

/// <summary>Owns one temporary original entry for existing filename-based preview decoders.</summary>
public sealed class CabinetEntryMaterialization : IAsyncDisposable
{
    private readonly string _directory;
    private bool _disposed;

    /// <summary>Captures the exact owned paths after materialization succeeds.</summary>
    private CabinetEntryMaterialization(string directory, string path)
    {
        _directory = directory;
        FilePath = path;
    }

    /// <summary>The independent original payload, retaining a safe version of the original filename.</summary>
    public string FilePath { get; }

    /// <summary>Copies one entry while the caller retains its source lease; it never expands the whole archive.</summary>
    public static async Task<CabinetEntryMaterialization> CreateAsync(InstallShieldAssetSource source,
        AssetReference reference, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        var entry = source.GetEntry(reference);
        var directory = Path.Combine(Path.GetTempPath(), "AweMultitool", "archive-preview", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, Path.GetFileName(ArchiveExtractionPath.CanonicalRelativePath(entry.OriginalPath)));
        var created = false;
        try
        {
            await using var input = await source.OpenReadAsync(reference, cancellationToken).ConfigureAwait(false);
            await using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write,
                             FileShare.None, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                created = true;
                await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
            }
            cancellationToken.ThrowIfCancellationRequested();
            return new CabinetEntryMaterialization(directory, path);
        }
        catch
        {
            if (created) File.Delete(path);
            Directory.Delete(directory);
            throw;
        }
    }

    /// <summary>Deletes only this materialization's file and now-empty owned directory.</summary>
    public ValueTask DisposeAsync()
    {
        if (_disposed) return ValueTask.CompletedTask;
        File.Delete(FilePath);
        Directory.Delete(_directory);
        _disposed = true;
        return ValueTask.CompletedTask;
    }
}
