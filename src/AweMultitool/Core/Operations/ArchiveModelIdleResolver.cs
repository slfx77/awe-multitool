// SPDX-License-Identifier: 0BSD
using System.Security.Cryptography;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Formats.Scene;
using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Core.Operations;

/// <summary>Resolves verified actor idles using evidence from the selected model's retained source only.</summary>
internal static class ArchiveModelIdleResolver
{
    /// <summary>Checks existing engine profiles without replacing an explicit reader choice or opening physical paths.</summary>
    /// <param name="request">The exact borrowed model occurrence and complete companion catalog.</param>
    /// <param name="observeRead">Optional stream owner recording evidence in the same thumbnail fingerprint.</param>
    /// <param name="token">Source and thumbnail lifetime, checked during enumeration, reading and matching.</param>
    /// <returns>A verified source-relative idle binding, or null for unavailable, ambiguous or changed evidence.</returns>
    /// <remarks>The existing model reader still validates the selected clip and anatomy. Evidence does not authorize
    /// a neighboring installation, duplicate archive occurrence, or a clip outside this retained catalog.</remarks>
    /// <exception cref="OperationCanceledException">The source or thumbnail request was retired.</exception>
    internal static async Task<ModelIdleBinding?> ResolveAsync(ArchiveModelPreviewRequest request,
        Func<AssetReference, Stream, Stream>? observeRead, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request);
        token.ThrowIfCancellationRequested();
        var selected = request.Source.GetEntry(request.Reference);
        if (selected.OmtEntry is not null) return null;
        // BFBB's independently selected default clip and outfit can fill whichever explicit axis is absent.
        // Other engines retain their existing explicit-choice suppression.
        if (request.ReaderOptions.Count != 0 &&
            !(Gr2ModelIdleBinding.IsInitialAppearanceCandidate(selected.OriginalPath) && request.ReaderOptions.Keys.All(key =>
                  key is GrannyModelSourceOptions.OwnAnimationOption or GrannyModelSourceOptions.AnimationSourceOption or
                      GrannyModelSourceOptions.AnimationOccurrenceOption or GrannyModelSourceOptions.BfbbOutfitSourceOption or
                      GrannyModelSourceOptions.BfbbOutfitOccurrenceOption))) return null;
        var extension = Path.GetExtension(selected.OriginalPath);
        if (!extension.Equals(".grn", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".gr2", StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            await using var source = new ArchiveModelAssetSource(request.Source, token, observeRead);
            var model = source.GetItem(request.Reference).Reference.Path;
            var eom = extension.Equals(".grn", StringComparison.OrdinalIgnoreCase) &&
                GrnEomIdleBinding.TryGetSourceEvidence(model, out _, out _);
            if (extension.Equals(".grn", StringComparison.OrdinalIgnoreCase) && !eom)
            {
                var candidate = GamClassTable.GetSourceModelIdleCandidate(model);
                if (candidate is null || GamClassTable.SourceModelIdleExecutableLength is not { } expectedLength) return null;
                var executable = await FindUniqueAsync(source, candidate.ExecutablePath, token).ConfigureAwait(false);
                if (executable?.Length != expectedLength) return null;
                var digest = await HashAsync(source, executable, expectedLength, token).ConfigureAwait(false);
                var verified = GamClassTable.MatchVerifiedIdleForSourceModel(model, digest);
                return verified is null ? null : ModelIdleBinding.FromSourceRegistration(model, verified);
            }
            string executablePath;
            string scenePath;
            Gr2NpcIdleProfile? profile = null;
            if (!(eom
                    ? GrnEomIdleBinding.TryGetSourceEvidence(model, out executablePath, out scenePath)
                    : Gr2ModelIdleBinding.TryGetSourceEvidence(model, out executablePath, out scenePath, out profile))) return null;
            var engineLength = eom ? GrnEomIdleBinding.ExecutableLength : profile!.ExecutableLength;
            var engineRevision = eom ? GrnEomIdleBinding.ExecutableRevision : profile!.ExecutableSha256;
            var maximumSceneBytes = eom ? GrnEomIdleBinding.MaximumSceneBytes : Gr2ModelIdleBinding.MaximumSceneBytes;
            var engine = await FindUniqueAsync(source, executablePath, token).ConfigureAwait(false);
            if (engine?.Length != engineLength) return null;
            var engineDigest = await HashAsync(source, engine, engineLength, token).ConfigureAwait(false);
            if (!Convert.ToHexString(engineDigest).Equals(engineRevision, StringComparison.OrdinalIgnoreCase))
                return null;
            // A profile whose executable alone establishes the role has no declaration to read.
            if (!eom && profile!.ScenePath is null) return Gr2ModelIdleBinding.MatchSource(model, engineDigest, null, token);
            var sceneEntry = await FindUniqueAsync(source, scenePath, token).ConfigureAwait(false);
            if (sceneEntry?.Length is not > 0 || sceneEntry.Length > maximumSceneBytes) return null;
            var bytes = new byte[checked((int)sceneEntry.Length.Value)];
            await using (var input = await source.OpenReadAsync(sceneEntry.Reference, token).ConfigureAwait(false))
            {
                for (var offset = 0; offset < bytes.Length;)
                {
                    var count = Math.Min(64 * 1024, bytes.Length - offset);
                    await input.ReadExactlyAsync(bytes.AsMemory(offset, count), token).ConfigureAwait(false);
                    offset += count;
                }
                await RequireEndAsync(input, token).ConfigureAwait(false);
            }
            using var scene = SceneFile.Parse(bytes, scenePath, token);
            return eom ? GrnEomIdleBinding.MatchSource(model, engineDigest, scene, token)
                : Gr2ModelIdleBinding.MatchSource(model, engineDigest, scene, token);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or InvalidDataException or
            NotSupportedException or ArgumentException)
        {
            token.ThrowIfCancellationRequested();
            return null;
        }
    }

    /// <summary>Finds one exact authored path; repeated archive records remain ambiguous even when their bytes match.</summary>
    /// <param name="source">The borrowed catalog projection with original occurrence identities.</param>
    /// <param name="path">An already normalized source-relative evidence path.</param>
    /// <param name="token">Cancellation during metadata traversal.</param>
    /// <returns>The unique entry, or null when absent or ambiguous.</returns>
    private static async Task<AssetEntry?> FindUniqueAsync(ArchiveModelAssetSource source, string path, CancellationToken token)
    {
        AssetEntry? found = null;
        var separator = path.LastIndexOf('/');
        await foreach (var entry in source.EnumerateAsync(separator < 0 ? null : path[..separator], token).ConfigureAwait(false))
        {
            token.ThrowIfCancellationRequested();
            if (!source.PathComparer.Equals(entry.Reference.Path, path)) continue;
            if (found is not null) return null;
            found = entry;
        }
        return found;
    }

    /// <summary>Hashes exact revision bytes through one fixed-size buffer without staging an executable payload.</summary>
    /// <param name="source">The borrowed source used by model and companion reads.</param>
    /// <param name="entry">Unique executable occurrence with a verified expected extent.</param>
    /// <param name="length">The exact profile length, checked again against EOF.</param>
    /// <param name="token">Cancellation between bounded reads and before publishing the digest.</param>
    /// <returns>The complete SHA-256 digest of the observed evidence.</returns>
    /// <exception cref="IOException">The source cannot supply exactly the captured revision length.</exception>
    private static async Task<byte[]> HashAsync(ArchiveModelAssetSource source, AssetEntry entry, long length, CancellationToken token)
    {
        await using var input = await source.OpenReadAsync(entry.Reference, token).ConfigureAwait(false);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[64 * 1024];
        for (long offset = 0; offset < length;)
        {
            var count = (int)Math.Min(buffer.Length, length - offset);
            await input.ReadExactlyAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            hash.AppendData(buffer, 0, count);
            offset += count;
        }
        await RequireEndAsync(input, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return hash.GetHashAndReset();
    }

    /// <summary>Rejects changed extents on forward-only evidence streams without reading an unbounded tail.</summary>
    /// <param name="input">The borrowed cursor positioned at its captured end.</param>
    /// <param name="token">The current evidence lifetime.</param>
    /// <returns>Completion when the original extent is still exact.</returns>
    /// <exception cref="IOException">Additional source bytes exist beyond the captured catalog extent.</exception>
    private static async Task RequireEndAsync(Stream input, CancellationToken token)
    {
        if (await input.ReadAsync(new byte[1], token).ConfigureAwait(false) != 0)
            throw new IOException("Idle evidence length changed after catalog enumeration.");
        token.ThrowIfCancellationRequested();
    }
}
