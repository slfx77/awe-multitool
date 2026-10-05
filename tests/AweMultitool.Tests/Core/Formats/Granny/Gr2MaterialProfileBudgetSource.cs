// SPDX-License-Identifier: 0BSD
using System.Runtime.CompilerServices;
using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Generates catalog metadata for admission-limit tests without retaining a large catalog or payload.</summary>
internal sealed class Gr2MaterialProfileBudgetSource(int entries) : IAssetSource
{
    /// <inheritdoc />
    public string Id { get; } = "gr2-material-budget:" + Guid.NewGuid().ToString("N");
    /// <inheritdoc />
    public string DisplayName => "Material evidence admission fixture";
    /// <inheritdoc />
    public StringComparer PathComparer => StringComparer.Ordinal;
    /// <summary>Counts yielded records rather than allocating a metadata list.</summary>
    internal int Enumerated { get; private set; }
    /// <summary>Counts unexpected payload-open attempts.</summary>
    internal int Opened { get; private set; }

    /// <summary>Yields a fixed non-evidence record repeatedly; each occurrence still consumes catalog traversal work.</summary>
    /// <param name="prefix">Optional source-relative directory filter.</param>
    /// <param name="cancellationToken">Cancels between generated records.</param>
    /// <returns>Exactly the requested number of records unless canceled or the directory excludes this record.</returns>
    public async IAsyncEnumerable<AssetEntry> EnumerateAsync(string? prefix = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var entry = new AssetEntry(new AssetReference(Id, "other/item.bin"), 0);
        for (var index = 0; index < entries; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (prefix is not null && !AssetPath.IsWithin(entry.Reference.Path, prefix, PathComparer)) continue;
            Enumerated++;
            yield return entry;
        }
        await Task.CompletedTask;
    }

    /// <summary>Rejects unexpected reads, since discovery bounds must be enforced entirely from metadata.</summary>
    /// <param name="reference">The unexpected original source occurrence.</param>
    /// <param name="cancellationToken">Cancellation observed before recording an open attempt.</param>
    /// <returns>This method always throws.</returns>
    /// <exception cref="InvalidOperationException">The code under test attempted a payload read.</exception>
    public ValueTask<Stream> OpenReadAsync(AssetReference reference, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Opened++;
        throw new InvalidOperationException("Catalog admission must not open " + reference);
    }

    /// <summary>Completes without external resources; generated metadata retains no source handles.</summary>
    /// <returns>An already completed retirement.</returns>
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
