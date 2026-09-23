using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Supplies explicit source path equality while retaining a real Shared folder source's lifetime.</summary>
/// <param name="comparer">The source equality policy supplied by the test.</param>
internal sealed class AudioSelectionTestSource(StringComparer comparer) : IAssetSource
{
    private readonly FolderAssetSource _inner = new(Path.GetTempPath());

    /// <summary>The existing folder source identity used by the actual Shared browsing session.</summary>
    public string Id => _inner.Id;

    /// <summary>The unused source display name.</summary>
    public string DisplayName => _inner.DisplayName;

    /// <summary>The test's explicit source equality policy, independent of the host operating system.</summary>
    public StringComparer PathComparer => comparer;

    /// <summary>Delegates ordinary source enumeration; selection tests do not enumerate fixture payloads.</summary>
    /// <param name="prefix">Optional source-relative prefix.</param>
    /// <param name="cancellationToken">Cancellation of source enumeration.</param>
    /// <returns>The real source's asynchronous metadata enumeration.</returns>
    public IAsyncEnumerable<AssetEntry> EnumerateAsync(string? prefix = null, CancellationToken cancellationToken = default) =>
        _inner.EnumerateAsync(prefix, cancellationToken);

    /// <summary>Delegates ordinary streaming reads; selection tests never request a payload.</summary>
    /// <param name="reference">The source-relative identity.</param>
    /// <param name="cancellationToken">Cancellation of source access.</param>
    /// <returns>The real source's owned read stream.</returns>
    public ValueTask<Stream> OpenReadAsync(AssetReference reference, CancellationToken cancellationToken = default) =>
        _inner.OpenReadAsync(reference, cancellationToken);

    /// <summary>Retires the real folder source through the owning Shared browser session.</summary>
    /// <returns>The completed source retirement.</returns>
    public ValueTask DisposeAsync() => _inner.DisposeAsync();
}
