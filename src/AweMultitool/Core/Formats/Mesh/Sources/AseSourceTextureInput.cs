using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Opens an exact retained texture occurrence without resolving any physical filename.</summary>
internal static class AseSourceTextureInput
{
    /// <summary>Returns an owning seekable cursor; forward-only companions use the existing bounded byte reader.</summary>
    /// <param name="item">The exact caller-retained source occurrence.</param>
    /// <param name="cancellationToken">Cancels opening and bounded forward-only preparation.</param>
    /// <returns>A caller-owned stream positioned at the original input start.</returns>
    /// <exception cref="NotSupportedException">A forward-only payload exceeds the 128 MiB companion limit.</exception>
    /// <remarks>Seekable containers are not copied or scanned. No source owner or folder is materialized.</remarks>
    internal static Stream Open(ModelSourceItem item, CancellationToken cancellationToken)
    {
        var input = item.OpenReadAsync(cancellationToken).AsTask().GetAwaiter().GetResult();
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (input.CanSeek) return input;
            if (item.Length > AseModelReadCache.MaximumCompanionBytes)
                throw new NotSupportedException("A forward-only ASE texture container exceeds the 128 MiB companion limit.");
            var bytes = AseModelSourceReader.ReadBytes(input, AseModelReadCache.MaximumCompanionBytes, cancellationToken);
            input.Dispose();
            return new MemoryStream(bytes, writable: false);
        }
        catch (Exception failure)
        {
            try { input.Dispose(); }
            catch (Exception cleanupFailure) { throw new AggregateException(failure, cleanupFailure); }
            throw;
        }
    }
}
