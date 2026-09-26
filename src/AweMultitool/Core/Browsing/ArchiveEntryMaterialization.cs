using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Playback;

namespace AweMultitool.Core.Browsing;

/// <summary>Owns one temporary original entry for existing filename-based preview decoders.</summary>
public sealed class ArchiveEntryMaterialization : IAsyncDisposable
{
    private readonly PreparedMediaFile _file;

    /// <summary>Captures the exact owned paths after materialization succeeds.</summary>
    private ArchiveEntryMaterialization(PreparedMediaFile file)
    {
        _file = file;
    }

    /// <summary>The independent original payload, retaining a valid format suffix; display names remain in the catalog.</summary>
    public string FilePath => _file.FilePath;

    /// <summary>Copies one exact entry through shared bounded preparation while the caller retains its source lease.</summary>
    /// <param name="source">The original archive retained until copying and source verification finish.</param>
    /// <param name="reference">The exact catalog record; duplicate original paths remain separate identities.</param>
    /// <param name="cancellationToken">Cancels source decoding and exact-length preparation.</param>
    /// <returns>An owner of only the complete prepared file and its private directory.</returns>
    public static Task<ArchiveEntryMaterialization> CreateAsync(IArchiveAssetSource source,
        AssetReference reference, CancellationToken cancellationToken = default) =>
        CreateAsync(AssetBrowserCatalog.FromArchive(source), reference, cancellationToken);

    /// <summary>Copies an admitted folder or archive entry through the same shared bounded preparation.</summary>
    /// <param name="source">The borrowed catalog whose caller retains the original source lease.</param>
    /// <param name="reference">The exact original file or record identity.</param>
    /// <param name="cancellationToken">Cancels reads and removes incomplete prepared output.</param>
    /// <returns>The owner of one independent complete file; the caller owns the input source throughout.</returns>
    /// <remarks>Preview admission decides the payload limit before calling this method. Copying uses a bounded buffer,
    /// verifies the captured length and never treats a folder metadata catalog as an immutable file-content snapshot.</remarks>
    public static async Task<ArchiveEntryMaterialization> CreateAsync(AssetBrowserCatalog source,
        AssetReference reference, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        var entry = source.GetEntry(reference);
        var extension = SafeExtension(Path.GetExtension(entry.ExportPath));
        PreparedMediaFile? file = null;
        try
        {
            await using (var input = await source.OpenReadAsync(reference, cancellationToken).ConfigureAwait(false))
            {
                if (input.CanSeek && input.Length != entry.Length)
                    throw new InvalidDataException("The original entry length changed after its catalog was prepared.");
                file = await PreparedMediaFile.CreateAsync(input, extension, entry.Length,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            cancellationToken.ThrowIfCancellationRequested();
            return new ArchiveEntryMaterialization(file);
        }
        catch (Exception failure)
        {
            if (file is not null)
                try { await file.DisposeAsync().ConfigureAwait(false); }
                catch (Exception cleanupFailure) { failure.Data["ArchiveEntryMaterialization.CleanupFailure"] = cleanupFailure; }
            throw;
        }
    }

    /// <summary>Deletes only this materialization's file and now-empty owned directory.</summary>
    public ValueTask DisposeAsync() => _file.DisposeAsync();

    /// <summary>Retains a safe source suffix for native decoders without using source names as temporary paths.</summary>
    /// <param name="extension">The original final suffix, possibly absent or containing nonportable characters.</param>
    /// <returns>A short ASCII format suffix, or .bin so byte-based admission remains possible.</returns>
    private static string SafeExtension(string extension)
    {
        if (extension.Length is < 2 or > 17 || extension[0] != '.') return ".bin";
        foreach (var character in extension.AsSpan(1))
            if (!char.IsAsciiLetterOrDigit(character)) return ".bin";
        return extension;
    }
}
