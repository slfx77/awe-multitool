using Slfx77.Multitool.Core.IO;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Opens an exact retained texture occurrence without resolving any physical filename.</summary>
internal sealed class AseSourceTextureInput : IDisposable
{
    private readonly IDisposable _owner;

    /// <summary>Retains one opened cursor or temporary snapshot through all borrowed reads.</summary>
    /// <param name="stream">The seekable cursor used by container metadata and canvas decoders.</param>
    /// <param name="owner">The single owner retired when the caller finishes reading.</param>
    private AseSourceTextureInput(Stream stream, IDisposable owner)
    {
        Stream = stream;
        _owner = owner;
    }

    /// <summary>Gets the caller-borrowed seekable cursor, valid until this owner is disposed.</summary>
    internal Stream Stream { get; }

    /// <summary>Returns an owning seekable cursor; forward-only companions use a bounded temporary snapshot.</summary>
    /// <param name="item">The exact caller-retained source occurrence.</param>
    /// <param name="cancellationToken">Cancels opening and bounded forward-only preparation.</param>
    /// <returns>A caller-owned input positioned at the original input start.</returns>
    /// <exception cref="NotSupportedException">A forward-only payload exceeds the 128 MiB companion limit.</exception>
    /// <remarks>Seekable containers are not copied or scanned. No source owner or folder is materialized.</remarks>
    internal static AseSourceTextureInput Open(ModelSourceItem item, CancellationToken cancellationToken)
    {
        var input = item.OpenReadAsync(cancellationToken).AsTask().GetAwaiter().GetResult();
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (input.CanSeek) return new AseSourceTextureInput(input, input);
            if (item.Length > AseModelReadCache.MaximumCompanionBytes)
                throw new NotSupportedException("A forward-only ASE texture container exceeds the 128 MiB companion limit.");
            var snapshot = SeekableInputSnapshot.Create(input, AseModelReadCache.MaximumCompanionBytes, cancellationToken);
            try
            {
                input.Dispose();
                return new AseSourceTextureInput(snapshot.Stream, snapshot);
            }
            catch
            {
                snapshot.Dispose();
                throw;
            }
        }
        catch (Exception failure)
        {
            try { input.Dispose(); }
            catch (Exception cleanupFailure) { throw new AggregateException(failure, cleanupFailure); }
            throw;
        }
    }

    /// <summary>Closes the opened source or deletes its temporary snapshot after all borrowed reads finish.</summary>
    public void Dispose() => _owner.Dispose();
}
