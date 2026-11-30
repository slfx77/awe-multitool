// SPDX-License-Identifier: 0BSD
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models.Sources;
using Slfx77.Multitool.Media.IO;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Qualifies the measured LCP material lookup from exact installation-local engine and DLL bytes.</summary>
/// <remarks>Missing, ambiguous or different revision evidence preserves the generic material policy.
/// This profile changes texture selection only; it does not qualify draw-state, culling or alpha behavior.</remarks>
internal sealed class Gr2MaterialTextureProfile
{
    internal const string Profile = "lcp-pc-20050916-material-type2-v1";
    internal const int ExecutableLength = Gr2ModelIdleBinding.ExecutableLength;
    internal const string ExecutableRevision = Gr2ModelIdleBinding.ExecutableRevision;
    internal const int LibraryLength = 369_719;
    internal const string LibraryRevision = "bf8352a753a7b769faa3fdd4b10ed1b95bf5de2b5432ff5c097a7d87bfb6fb33";
    private const int MaximumAncestors = 256;
    private const int MaximumCatalogEntries = 100_000;

    /// <summary>Retains the immutable provenance of one fully matched revision pair.</summary>
    /// <param name="sourceEvidenceJson">Exact evidence references, lengths and hashes already admitted by Match.</param>
    private Gr2MaterialTextureProfile(string sourceEvidenceJson)
    {
        PolicyId = Profile;
        SourceEvidenceJson = sourceEvidenceJson;
    }

    /// <summary>The invariant policy identified by the retained static engine evidence.</summary>
    internal string PolicyId { get; }
    /// <summary>Exact consumed executable and DLL identities, lengths and complete SHA-256 digests.</summary>
    internal string SourceEvidenceJson { get; }

    /// <summary>Qualifies the nearest physical installation evidence pair, recording the same bytes used for matching.</summary>
    /// <param name="modelPath">The selected physical model; no executable or model is executed.</param>
    /// <param name="content">Optional existing exact-read fingerprint shared by model and companion preparation.</param>
    /// <param name="token">Cancellation during discovery, bounded reads and hashing.</param>
    /// <returns>The matched profile, or null for absent, unreadable, ambiguous or unqualified evidence.</returns>
    /// <remarks>The first ancestor containing either evidence filename is the boundary; an incomplete or changed
    /// nested installation never inherits a qualifying pair from an outer directory.</remarks>
    /// <exception cref="NotSupportedException">Discovery exceeds its ancestor or encoded evidence byte limit.</exception>
    internal static Gr2MaterialTextureProfile? Find(string modelPath, SourceReadFingerprint? content = null,
        CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        token.ThrowIfCancellationRequested();
        try
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(modelPath));
            for (var depth = 0; directory is not null && depth < MaximumAncestors; depth++)
            {
                token.ThrowIfCancellationRequested();
                var executable = Path.Combine(directory, "sb_lcp.exe");
                var library = Path.Combine(directory, "granny2.dll");
                var hasExecutable = Exists(executable);
                var hasLibrary = Exists(library);
                if (hasExecutable || hasLibrary)
                {
                    if (!hasExecutable || !hasLibrary || new FileInfo(executable).Length != ExecutableLength ||
                        new FileInfo(library).Length != LibraryLength) return null;
                    var executableBytes = SourceFileRead.ReadAllBytes(executable, ExecutableLength, content, token);
                    var executableHash = SHA256.HashData(executableBytes);
                    token.ThrowIfCancellationRequested();
                    if (!Matches(executableHash, ExecutableRevision)) return null;
                    var libraryBytes = SourceFileRead.ReadAllBytes(library, LibraryLength, content, token);
                    return Match(executable, executableBytes.Length, executableHash, library, libraryBytes.Length,
                        SHA256.HashData(libraryBytes), token);
                }
                directory = Path.GetDirectoryName(directory);
            }
            if (directory is not null)
                throw new NotSupportedException("Material revision discovery exceeds 256 ancestor directories.");
            return null;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            token.ThrowIfCancellationRequested();
            return null;
        }
    }

    /// <summary>Qualifies evidence using only the model's retained source and exact original occurrence identities.</summary>
    /// <param name="context">The borrowed model/source context; its caller retains all source leases.</param>
    /// <param name="token">Cancellation during metadata discovery and bounded evidence reads.</param>
    /// <returns>The matched profile, or null when the nearest installation evidence is absent or unqualified.</returns>
    /// <remarks>Archive thumbnail sources observe these same reads through their existing fingerprint wrapper.
    /// No physical path or basename-only companion fallback is opened.</remarks>
    /// <exception cref="NotSupportedException">Discovery exceeds its ancestor/catalog limits or the source cannot support an evidence read.</exception>
    internal static Gr2MaterialTextureProfile? Find(ModelReadContext context, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        token.ThrowIfCancellationRequested();
        try { return FindAsync(context.Item, token).GetAwaiter().GetResult(); }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            token.ThrowIfCancellationRequested();
            return null;
        }
    }

    /// <summary>Admits a complete observed pair without filesystem or source access.</summary>
    /// <param name="executableIdentity">Exact physical or source-occurrence identity of the executable read.</param>
    /// <param name="executableLength">Actual complete executable byte count.</param>
    /// <param name="executableSha256">Full digest of the consumed executable bytes.</param>
    /// <param name="libraryIdentity">Exact physical or source-occurrence identity of the co-located DLL read.</param>
    /// <param name="libraryLength">Actual complete DLL byte count.</param>
    /// <param name="librarySha256">Full digest of the consumed DLL bytes.</param>
    /// <param name="token">Cancellation before publishing revision authority.</param>
    /// <returns>A qualified immutable profile, or null unless both exact revisions and extents match.</returns>
    /// <remarks>Callers establish installation and occurrence locality before invoking this pure digest seam.</remarks>
    internal static Gr2MaterialTextureProfile? Match(string executableIdentity, long executableLength,
        ReadOnlySpan<byte> executableSha256, string libraryIdentity, long libraryLength,
        ReadOnlySpan<byte> librarySha256, CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executableIdentity);
        ArgumentException.ThrowIfNullOrWhiteSpace(libraryIdentity);
        token.ThrowIfCancellationRequested();
        if (executableLength != ExecutableLength || libraryLength != LibraryLength ||
            !Matches(executableSha256, ExecutableRevision) || !Matches(librarySha256, LibraryRevision)) return null;
        return new Gr2MaterialTextureProfile(new JsonObject
        {
            ["policy"] = Profile,
            ["executable"] = new JsonObject
            {
                ["sourceIdentity"] = executableIdentity,
                ["length"] = executableLength,
                ["sha256"] = ExecutableRevision
            },
            ["library"] = new JsonObject
            {
                ["sourceIdentity"] = libraryIdentity,
                ["length"] = libraryLength,
                ["sha256"] = LibraryRevision
            }
        }.ToJsonString());
    }

    /// <summary>Indexes only ancestor-local evidence and rejects duplicate original occurrences before opening either file.</summary>
    /// <param name="model">The borrowed source occurrence determining the installation ancestry.</param>
    /// <param name="token">Cancellation during bounded catalog traversal and stream reads.</param>
    /// <returns>The qualified profile, or null for any missing, duplicate or mismatched evidence.</returns>
    private static async Task<Gr2MaterialTextureProfile?> FindAsync(ModelSourceItem model, CancellationToken token)
    {
        var source = model.Source;
        var ancestors = new List<string>();
        var directory = Parent(model.Reference.Path);
        while (true)
        {
            if (ancestors.Count == MaximumAncestors)
                throw new NotSupportedException("Material revision discovery exceeds 256 ancestor directories.");
            ancestors.Add(directory);
            if (directory.Length == 0) break;
            directory = Parent(directory);
        }
        var allowed = new HashSet<string>(ancestors, source.PathComparer);
        var evidence = new Dictionary<string, (AssetEntry? Executable, AssetEntry? Library, bool Ambiguous)>(source.PathComparer);
        var visited = 0;
        await foreach (var entry in source.EnumerateAsync(cancellationToken: token).ConfigureAwait(false))
        {
            token.ThrowIfCancellationRequested();
            if (++visited > MaximumCatalogEntries)
                throw new NotSupportedException("Material revision discovery exceeds 100,000 catalog entries.");
            var path = entry.Reference.Path;
            var parent = Parent(path);
            if (!allowed.Contains(parent)) continue;
            var name = path[(path.LastIndexOf('/') + 1)..];
            var executable = source.PathComparer.Equals(name, "sb_lcp.exe");
            if (!executable && !source.PathComparer.Equals(name, "granny2.dll")) continue;
            evidence.TryGetValue(parent, out var pair);
            var duplicate = executable ? pair.Executable is not null : pair.Library is not null;
            evidence[parent] = executable
                ? (entry, pair.Library, pair.Ambiguous || duplicate)
                : (pair.Executable, entry, pair.Ambiguous || duplicate);
        }
        foreach (var ancestor in ancestors)
        {
            token.ThrowIfCancellationRequested();
            if (!evidence.TryGetValue(ancestor, out var pair)) continue;
            if (pair.Ambiguous || pair.Executable?.Length != ExecutableLength || pair.Library?.Length != LibraryLength)
                return null;
            var executable = new ModelSourceItem(source, pair.Executable);
            var library = new ModelSourceItem(source, pair.Library);
            var executableHash = await HashAsync(executable, ExecutableLength, token).ConfigureAwait(false);
            if (!Matches(executableHash, ExecutableRevision)) return null;
            var libraryHash = await HashAsync(library, LibraryLength, token).ConfigureAwait(false);
            return Match(executable.Reference.ToString(), ExecutableLength, executableHash,
                library.Reference.ToString(), LibraryLength, libraryHash, token);
        }
        return null;
    }

    /// <summary>Hashes an exact evidence extent through one 64 KiB buffer and requires immediate EOF.</summary>
    /// <param name="item">The exact retained evidence occurrence; the source owner remains borrowed.</param>
    /// <param name="length">The already admitted revision extent.</param>
    /// <param name="token">Cancellation around opening, each chunk and publication.</param>
    /// <returns>The complete SHA-256 digest; the owned cursor is disposed on every exit.</returns>
    /// <exception cref="IOException">Evidence is truncated or has grown beyond its catalog extent.</exception>
    private static async Task<byte[]> HashAsync(ModelSourceItem item, int length, CancellationToken token)
    {
        await using var input = await item.OpenReadAsync(token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[64 * 1024];
        for (var offset = 0; offset < length;)
        {
            token.ThrowIfCancellationRequested();
            var count = Math.Min(buffer.Length, length - offset);
            await input.ReadExactlyAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            hash.AppendData(buffer, 0, count);
            offset += count;
        }
        if (await input.ReadAsync(buffer.AsMemory(0, 1), token).ConfigureAwait(false) != 0)
            throw new IOException("Material revision evidence changed length after catalog enumeration.");
        token.ThrowIfCancellationRequested();
        return hash.GetHashAndReset();
    }

    /// <summary>Gets a normalized source path's parent without resolving physical paths.</summary>
    /// <param name="path">Canonical source-relative path using forward slashes.</param>
    /// <returns>The parent without its trailing separator, or the empty source root.</returns>
    private static string Parent(string path) => path.LastIndexOf('/') is var index && index >= 0 ? path[..index] : string.Empty;

    /// <summary>Checks complete digest equality; prefixes and names never qualify revision identity.</summary>
    /// <param name="digest">Observed SHA-256 bytes.</param><param name="expected">The recorded complete lowercase digest.</param>
    /// <returns>Whether exactly 32 observed bytes match the recorded revision.</returns>
    private static bool Matches(ReadOnlySpan<byte> digest, string expected) =>
        digest.Length == 32 && Convert.ToHexStringLower(digest).Equals(expected, StringComparison.Ordinal);

    /// <summary>Distinguishes absent evidence from inaccessible evidence before walking farther outward.</summary>
    /// <param name="path">The exact installation-local evidence path.</param>
    /// <returns>Whether any filesystem entry exists at the path.</returns>
    private static bool Exists(string path)
    {
        try { _ = File.GetAttributes(path); return true; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }
}
