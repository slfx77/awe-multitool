// SPDX-License-Identifier: 0BSD
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using Slfx77.Multitool.Core.IO;
using Slfx77.Multitool.Core.Models.Sources;
using Slfx77.Multitool.Core.Playback;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Owns one seekable view of an exact sibling occurrence for the synchronous Granny reader.</summary>
/// <remarks>Seekable inputs stay on their retained source. Known-length forward-only inputs use Shared's
/// bounded temporary-file preparation. Unknown-length forward-only inputs use a bounded Shared snapshot.
/// The complete original digest still requires one full streaming pass.</remarks>
internal sealed class GrannySiblingTextureSource : IDisposable
{
    private Stream? _stream;
    private PreparedMediaFile? _prepared;
    private SeekableInputSnapshot? _snapshot;
    private long _origin;

    /// <summary>The original payload extent, excluding a borrowed stream's incoming prefix.</summary>
    internal long Length { get; private set; }

    /// <summary>The complete original sibling SHA-256 retained by the existing companion metadata schema.</summary>
    internal string Sha256 { get; private set; } = string.Empty;

    /// <summary>The unknown-length input extent charged against companion admission, without retaining it in memory.</summary>
    internal int BudgetedBytes { get; private set; }

    /// <summary>Acquires one occurrence, prepares seeking when needed, and hashes all original bytes without a container array.</summary>
    /// <param name="item">The exact occurrence whose source remains retained by the caller.</param>
    /// <param name="maximumFallbackBytes">Remaining encoded-companion budget for unknown-length forward-only inputs.</param>
    /// <param name="cancellationToken">Cancels opening, preparation and the full original hash scan.</param>
    /// <returns>An owner whose stream is positioned at the original payload after hashing.</returns>
    /// <exception cref="NotSupportedException">An unknown-length forward-only input exceeds its bounded fallback.</exception>
    /// <exception cref="OperationCanceledException">Preparation or hashing was canceled.</exception>
    /// <exception cref="AggregateException">Opening or preparation and cleanup both failed.</exception>
    internal static GrannySiblingTextureSource Open(ModelSourceItem item, int maximumFallbackBytes,
        CancellationToken cancellationToken)
    {
        var owner = new GrannySiblingTextureSource();
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var input = item.OpenReadAsync(cancellationToken).AsTask().GetAwaiter().GetResult();
            owner._stream = input;
            if (!input.CanSeek)
            {
                if (item.Length is { } length)
                {
                    owner._prepared = PreparedMediaFile.CreateAsync(input, ".omt", length,
                        cancellationToken: cancellationToken).GetAwaiter().GetResult();
                    input.Dispose();
                    owner._stream = null;
                    owner._stream = new FileStream(owner._prepared.FilePath, FileMode.Open, FileAccess.Read,
                        FileShare.Read, 65536, FileOptions.Asynchronous | FileOptions.RandomAccess);
                }
                else
                {
                    owner._snapshot = SeekableInputSnapshot.Create(input, maximumFallbackBytes, cancellationToken);
                    input.Dispose();
                    owner._stream = null;
                    owner._stream = owner._snapshot.Stream;
                    owner.BudgetedBytes = checked((int)owner._snapshot.Length);
                }
            }
            var stream = owner._stream;
            if (!stream.CanRead) throw new ArgumentException("The sibling source must be readable.", nameof(item));
            owner._origin = stream.Position;
            owner.Length = stream.Length - owner._origin;
            if (owner._origin < 0 || owner.Length < 0)
                throw new InvalidDataException("The sibling source position is outside its payload.");
            owner.Sha256 = owner._snapshot?.Sha256 ??
                Convert.ToHexStringLower(SHA256.HashDataAsync(stream, cancellationToken).AsTask().GetAwaiter().GetResult());
            stream.Position = owner._origin;
            cancellationToken.ThrowIfCancellationRequested();
            return owner;
        }
        catch (Exception failure)
        {
            try { owner.Dispose(); }
            catch (Exception cleanupFailure) { throw new AggregateException(failure, cleanupFailure); }
            throw;
        }
    }

    /// <summary>Restores the original payload origin before borrowing another bounded metadata or canvas reader.</summary>
    /// <returns>The existing owned stream; its borrower must leave ownership here.</returns>
    /// <exception cref="ObjectDisposedException">The sibling has retired.</exception>
    internal Stream Rewind()
    {
        ObjectDisposedException.ThrowIf(_stream is null, this);
        _stream.Position = _origin;
        return _stream;
    }

    /// <summary>Closes the retained cursor and retires prepared storage, attempting each owner even if another fails.</summary>
    /// <remarks>Successfully retired owners are cleared; a failed cleanup can be retried by the outer reader scope.</remarks>
    public void Dispose()
    {
        Exception? failure = null;
        try
        {
            _stream?.Dispose();
            _stream = null;
        }
        catch (Exception streamFailure) { failure = streamFailure; }
        try
        {
            _prepared?.DisposeAsync().AsTask().GetAwaiter().GetResult();
            _prepared = null;
        }
        catch (Exception cleanupFailure)
        {
            failure = failure is null ? cleanupFailure : new AggregateException(failure, cleanupFailure);
        }
        try
        {
            _snapshot?.Dispose();
            _snapshot = null;
        }
        catch (Exception snapshotFailure)
        {
            failure = failure is null ? snapshotFailure : new AggregateException(failure, snapshotFailure);
        }
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
