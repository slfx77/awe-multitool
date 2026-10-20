using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Playback;
using AweMultitool.Core.Operations;

namespace AweMultitool.Core.Browsing;

/// <summary>Owns one temporary original entry for existing filename-based preview decoders.</summary>
public sealed class ArchiveEntryMaterialization : IAsyncDisposable
{
    /// <summary>The fixed leading-byte budget for preview admission, independent of the original payload length.</summary>
    internal const int PreviewPrefixBytes = 512;
    /// <summary>Identifies the exact unfinished cursor owner, without transferring its original source.</summary>
    internal const string InputRetirementDataKey = "ArchiveEntryMaterialization.InputRetirement";
    /// <summary>Identifies returned prepared storage whose first cleanup attempt failed.</summary>
    internal const string PreparedFileRetirementDataKey = "ArchiveEntryMaterialization.PreparedFileRetirement";
    /// <summary>Preserves an independent cursor-close error on the original read or cancellation failure.</summary>
    internal const string InputCleanupFailureDataKey = "ArchiveEntryMaterialization.InputCleanupFailure";
    /// <summary>Retains the existing diagnostic key for an independent prepared-file cleanup error.</summary>
    internal const string FileCleanupFailureDataKey = "ArchiveEntryMaterialization.CleanupFailure";
    private static readonly IReadOnlyList<IReadOnlyList<string>> InputRetirementStages =
        [[PreparedMediaFile.RetirementDataKey], [InputRetirementDataKey], [PreparedFileRetirementDataKey]];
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
    public static Task<ArchiveEntryMaterialization> CreateAsync(AssetBrowserCatalog source,
        AssetReference reference, CancellationToken cancellationToken = default) =>
        CreateAsync(source, reference, null, cancellationToken);

    /// <summary>Checks recognized preview formats before creating storage, then captures the exact same opened input.</summary>
    /// <param name="source">The catalog retained by the caller's original source lease.</param>
    /// <param name="reference">The exact original file or archive occurrence.</param>
    /// <param name="maximumPreviewPixels">The positive decoded-image area limit.</param>
    /// <param name="maximumImageBytes">The optional positive encoded-image limit; WAVE and unknown media bypass it.</param>
    /// <param name="maximumModelBytes">The positive encoded GLB limit.</param>
    /// <param name="cancellationToken">Cancels admission, copying and publication, retiring any opened input or owned output.</param>
    /// <returns>One complete immutable prepared input whose owner is transferred to the caller.</returns>
    /// <remarks>At most 512 leading bytes are retained. A positive image signature enforces the encoded limit even
    /// when metadata extends beyond that prefix. Available dimensions are checked without decoding pixels; inconclusive
    /// prefixes retain the original mandatory prepared-file checks and native media fallback. Forward-only archive
    /// streams replay their captured prefix through Shared's exact-length writer without reopening the source.
    /// Metadata inspection runs on the worker; memory and copy buffers do not scale with source length.</remarks>
    public static Task<ArchiveEntryMaterialization> CreatePreviewAsync(AssetBrowserCatalog source,
        AssetReference reference, long maximumPreviewPixels, long? maximumImageBytes = null,
        long maximumModelBytes = 256L * 1024 * 1024, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumPreviewPixels);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumModelBytes);
        if (maximumImageBytes is <= 0) throw new ArgumentOutOfRangeException(nameof(maximumImageBytes));
        return Task.Run(() => CreateAsync(source, reference,
            (prefix, length, token) => ArchivePreviewOperation.AdmitBeforeMaterialization(prefix, length,
                maximumPreviewPixels, maximumImageBytes, maximumModelBytes, token), cancellationToken), cancellationToken);
    }

    /// <summary>Projects failed preparation storage, cursor and returned-file owners without starting another cleanup attempt.</summary>
    /// <param name="failure">The completed original materialization failure or an aggregate containing it.</param>
    /// <returns>The cached preparation-before-cursor-before-returned-file owner, or null when no failed cleanup was declared.</returns>
    /// <remarks>The caller must retain this owner before its exact original source lease and retry only after readers
    /// drain. Failed Shared preparation storage is retained before the original cursor and any returned file.
    /// Lookup uses only declared owners and never reconstructs storage ownership from paths or diagnostics.</remarks>
    internal static IAsyncDisposable? GetInputRetirement(Exception failure) =>
        MediaInputRetirement.GetRetirement(failure, "ArchiveEntryMaterialization.ProjectedInputRetirement",
            InputRetirementStages, [], static resource => resource as IAsyncDisposable
                ?? throw new InvalidOperationException("Materialization retirement markers must support asynchronous disposal."));

    /// <summary>Retains the single opened source across optional prefix admission and exact-length preparation.</summary>
    /// <param name="source">The borrowed original catalog.</param><param name="reference">Its exact record identity.</param>
    /// <param name="admit">Optional preview admission over borrowed leading bytes and the captured full length.</param>
    /// <param name="cancellationToken">Cancels source reads and cleans incomplete output.</param>
    /// <returns>The owner of only the successfully prepared payload.</returns>
    private static async Task<ArchiveEntryMaterialization> CreateAsync(AssetBrowserCatalog source,
        AssetReference reference, Action<ReadOnlyMemory<byte>, long, CancellationToken>? admit,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        var entry = source.GetEntry(reference);
        var extension = SafeExtension(Path.GetExtension(entry.ExportPath));
        PreparedMediaFile? file = null;
        MediaInputOwner? inputOwner = null;
        var closeAttempted = false;
        var closed = false;
        try
        {
            var input = await source.OpenReadAsync(reference, cancellationToken).ConfigureAwait(false);
            inputOwner = new MediaInputOwner(input);
            if (input.CanSeek && input.Length != entry.Length)
            {
                throw new InvalidDataException("The original entry length changed after its catalog was prepared.");
            }
            if (admit is null)
            {
                file = await PreparedMediaFile.CreateAsync(input, extension, entry.Length,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            else
            {
                ArgumentOutOfRangeException.ThrowIfNegative(entry.Length);
                var prefix = new byte[(int)Math.Min(PreviewPrefixBytes, entry.Length)];
                var count = await input.ReadAtLeastAsync(prefix, prefix.Length, throwOnEndOfStream: false,
                    cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                admit(prefix.AsMemory(0, count), entry.Length, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                file = await PreparedMediaFile.CreateAsync(async (output, token) =>
                {
                    await output.WriteAsync(prefix.AsMemory(0, count), token).ConfigureAwait(false);
                    await input.CopyToAsync(output, 65536, token).ConfigureAwait(false);
                }, extension, entry.Length, cancellationToken).ConfigureAwait(false);
            }
            closeAttempted = true;
            await inputOwner.DisposeAsync().ConfigureAwait(false);
            closed = true;
            cancellationToken.ThrowIfCancellationRequested();
            return new ArchiveEntryMaterialization(file);
        }
        catch (Exception failure)
        {
            if (inputOwner is not null && !closeAttempted)
            {
                try
                {
                    await inputOwner.DisposeAsync().ConfigureAwait(false);
                    closed = true;
                }
                catch (Exception cleanupFailure)
                {
                    failure.Data[InputCleanupFailureDataKey] = cleanupFailure;
                }
            }
            if (inputOwner is not null && !closed)
            {
                failure.Data[InputRetirementDataKey] = inputOwner;
            }
            if (file is not null)
            {
                try
                {
                    await file.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception cleanupFailure)
                {
                    failure.Data[FileCleanupFailureDataKey] = cleanupFailure;
                    failure.Data[PreparedFileRetirementDataKey] = file;
                }
            }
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
