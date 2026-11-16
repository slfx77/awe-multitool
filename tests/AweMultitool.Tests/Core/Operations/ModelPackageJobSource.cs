// SPDX-License-Identifier: 0BSD
using System.Runtime.CompilerServices;
using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Retains one exact ASE occurrence while recording probe, full-read and source ownership independently.</summary>
internal sealed class ModelPackageJobSource : IAssetSource
{
    private readonly byte[] _bytes;
    private readonly bool _failReadRetirement;
    private readonly Func<CancellationToken, Task>? _beforeFullRead;

    /// <summary>Captures a small immutable model without creating physical source files.</summary>
    /// <param name="bytes">The fixture payload, copied before it is exposed to readers.</param>
    /// <param name="failReadRetirement">Whether the full-read stream fails its first retirement.</param>
    /// <param name="beforeFullRead">An optional awaited hook before allocating the full-read stream.</param>
    internal ModelPackageJobSource(byte[] bytes, bool failReadRetirement = false,
        Func<CancellationToken, Task>? beforeFullRead = null)
    {
        _bytes = bytes.ToArray();
        _failReadRetirement = failReadRetirement;
        _beforeFullRead = beforeFullRead;
        Entry = new AssetEntry(new AssetReference(Id, "models/actor.ase", "original-entry-7"), _bytes.Length);
    }

    /// <summary>The stable fixture-source identity.</summary>
    public string Id => "package-job-source";
    /// <summary>The label used only for source presentation.</summary>
    public string DisplayName => "Package job source";
    /// <summary>The explicit path equality policy independent of the host filesystem.</summary>
    public StringComparer PathComparer => StringComparer.Ordinal;
    /// <summary>The exact original model occurrence.</summary>
    internal AssetEntry Entry { get; }
    /// <summary>Opened probe and full-read streams in request order.</summary>
    internal List<ModelPackageJobInputStream> Inputs { get; } = [];
    /// <summary>Whether the caller, rather than a job, retired this source owner.</summary>
    internal bool Disposed { get; private set; }

    /// <summary>Enumerates fixture metadata without opening payloads or consulting physical paths.</summary>
    /// <param name="prefix">The optional source-relative subtree.</param>
    /// <param name="cancellationToken">Cancels enumeration before returning metadata.</param>
    /// <returns>The original occurrence when it is within the requested subtree.</returns>
    public async IAsyncEnumerable<AssetEntry> EnumerateAsync(string? prefix = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask;
        ObjectDisposedException.ThrowIf(Disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (prefix is null || AssetPath.IsWithin(Entry.Reference.Path, prefix, PathComparer)) yield return Entry;
    }

    /// <summary>Opens the exact occurrence, reserving the optional disposal failure for its full-read stream.</summary>
    /// <param name="reference">The unmodified model reference.</param>
    /// <param name="cancellationToken">Cancels opening before allocating an input.</param>
    /// <returns>A separately owned stream whose retirement does not dispose this source.</returns>
    /// <exception cref="FileNotFoundException">The caller substitutes a different occurrence.</exception>
    public async ValueTask<Stream> OpenReadAsync(AssetReference reference, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (!Entry.Reference.Equals(reference)) throw new FileNotFoundException("The fixture occurrence is absent.");
        if (Inputs.Count == 1 && _beforeFullRead is not null)
        {
            await _beforeFullRead(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
        }
        var stream = new ModelPackageJobInputStream(_bytes, _failReadRetirement && Inputs.Count == 1);
        Inputs.Add(stream);
        return stream;
    }

    /// <summary>Records caller-owned source retirement and closes any fixture input left by a failed assertion.</summary>
    /// <returns>Completion after every still-open fixture input closes.</returns>
    public async ValueTask DisposeAsync()
    {
        Disposed = true;
        foreach (var stream in Inputs)
            if (stream.CanRead) await stream.DisposeAsync().ConfigureAwait(false);
    }
}
