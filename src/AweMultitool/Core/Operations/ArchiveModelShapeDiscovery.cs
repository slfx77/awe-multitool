// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Operations;

/// <summary>Discovers embedded OMT shapes from exact catalog reads without extracting their containing archive.</summary>
internal static class ArchiveModelShapeDiscovery
{
    /// <summary>Reads strict bounded metadata on a worker and returns no retained streams or temporary payloads.</summary>
    /// <param name="source">The original catalog, retained by the caller's existing lease throughout this operation.</param>
    /// <param name="reference">The exact outer container occurrence, including any archive occurrence identity.</param>
    /// <param name="cancellationToken">Cancels admission, optional sequential staging, parsing and publication.</param>
    /// <returns>The original-order shape choices and byte-exact directory fingerprint.</returns>
    /// <exception cref="InvalidDataException">The source is not a valid strict OMT container.</exception>
    /// <exception cref="NotSupportedException">The revision, encoded size or directory exceeds its existing limits.</exception>
    /// <exception cref="IOException">The retained occurrence changes length or cannot be read.</exception>
    internal static Task<ArchiveModelShapeCatalog> ListAsync(AssetBrowserCatalog source, AssetReference reference,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(reference);
        return Task.Run(() => ListCoreAsync(source, reference, cancellationToken), cancellationToken);
    }

    /// <summary>Reads one exact original stream and retires any per-record staging before returning choices.</summary>
    /// <param name="source">The catalog retained by the caller's existing lease.</param>
    /// <param name="reference">The original outer occurrence to inspect.</param>
    /// <param name="token">Cancels source access, parsing and result publication.</param>
    /// <returns>Owned directory metadata with no remaining input handles.</returns>
    private static async Task<ArchiveModelShapeCatalog> ListCoreAsync(AssetBrowserCatalog source,
        AssetReference reference, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var selected = source.GetEntry(reference);
        Admit(selected);
        await using var input = await source.OpenReadAsync(reference, token).ConfigureAwait(false);
        return OmtSourceAccess.Read(input, selected.Length, stream =>
        {
            var (directory, fingerprint) = ReadDirectory(stream, selected.Length, token);
            var shapes = new List<ArchiveModelShape>();
            foreach (var entry in directory.SourceEntries)
            {
                token.ThrowIfCancellationRequested();
                if (entry.Type == OmtFile.ShapeType) shapes.Add(new ArchiveModelShape(entry.Ordinal, entry.Name, entry.Id));
            }
            token.ThrowIfCancellationRequested();
            return new ArchiveModelShapeCatalog(reference, fingerprint, shapes);
        }, token);
    }

    /// <summary>Applies the existing Files primary-payload limit before a read or temporary preparation is admitted.</summary>
    /// <param name="selected">Original metadata for the payload to inspect.</param>
    internal static void Admit(ArchiveCatalogEntry selected)
    {
        if (!selected.CanRead || selected.Length > ArchiveCatalogEntry.MaximumEntryBytes)
            throw new NotSupportedException("The model exceeds the 256 MiB Files preview input limit.");
    }

    /// <summary>Shares strict metadata validation and original-byte hashing between discovery and appearance preparation.</summary>
    /// <param name="source">The complete borrowed seekable container, positioned at its beginning.</param>
    /// <param name="length">The original catalog extent to verify before parsing.</param>
    /// <param name="token">Cancellation throughout bounded metadata reads.</param>
    /// <returns>The strict original directory and its length/header/directory hash.</returns>
    internal static (OmtDirectory Directory, string Fingerprint) ReadDirectory(Stream source, long length, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (source.Length != length) throw new IOException("The OMT container length changed after catalog enumeration.");
        source.Position = 0;
        var directory = OmtFile.ReadStrict(source, token);
        if (directory.Entries.Count > ModelDocument.MaximumNativeStates)
            throw new NotSupportedException("OMT presentation exceeds its 65,536 directory-entry admission limit.");
        return (directory, OmtAssetSource.Fingerprint(source, directory, token));
    }
}
