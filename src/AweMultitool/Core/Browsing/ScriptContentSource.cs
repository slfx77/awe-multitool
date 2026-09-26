// SPDX-License-Identifier: 0BSD
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Documents;

namespace AweMultitool.Core.Browsing;

/// <summary>Admits an original script file to the existing leased, bounded text and hex reader.</summary>
internal static class ScriptContentSource
{
    /// <summary>Validates the selected physical path and obtains its length without reading its payload.</summary>
    /// <param name="lease">The captured folder lease; ownership transfers only after successful completion.</param>
    /// <param name="root">The original folder root published with the accepted script catalog.</param>
    /// <param name="path">The selected original file path, never a decoded table or parsed-row label.</param>
    /// <param name="cancellationToken">Cancels admission before ownership transfers to the reader.</param>
    /// <returns>A lazy shared reader owning the supplied lease and retaining the source-relative identity.</returns>
    /// <exception cref="ArgumentException">The source is not the supplied folder, or the file is outside it or is its root.</exception>
    /// <exception cref="IOException">The source rejects a linked descendant, or file metadata cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The original file cannot be opened for reading.</exception>
    /// <exception cref="OperationCanceledException">The source snapshot or admission request was canceled.</exception>
    /// <remarks>The source controls containment and linked-file policy. The temporary metadata stream is closed
    /// before transferring ownership, so every failure leaves the lease with the caller. This reads current
    /// original file bytes when requested; a browser lease does not freeze bytes from the earlier script parse.</remarks>
    internal static async Task<AssetContentReader> CreateReaderAsync(BrowserLease lease, string root, string path,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using var admission = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken, lease.Snapshot.CancellationToken);
        var token = admission.Token;
        token.ThrowIfCancellationRequested();
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var rootIdentity = new Uri(fullRoot + Path.DirectorySeparatorChar).AbsoluteUri;
        if (lease.Snapshot.Source is not FolderAssetSource source ||
            !StringComparer.Ordinal.Equals(source.Id, rootIdentity))
            throw new ArgumentException("The script catalog root does not match the captured folder source.", nameof(root));
        var relative = AssetPath.Normalize(Path.GetRelativePath(fullRoot, Path.GetFullPath(path)));
        if (relative.Length == 0)
            throw new ArgumentException("Script contents require a file beneath the captured folder.", nameof(path));
        var reference = new AssetReference(source.Id, relative);
        long length;
        await using (var metadata = await source.OpenReadAsync(reference, token).ConfigureAwait(false))
        {
            token.ThrowIfCancellationRequested();
            length = metadata.Length;
        }
        token.ThrowIfCancellationRequested();
        return new AssetContentReader(lease, reference, length);
    }
}
