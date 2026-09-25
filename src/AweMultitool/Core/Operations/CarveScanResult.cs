namespace AweMultitool.Core.Operations;

/// <summary>Owns the exact scanned files until their independent recovery workflow and exports have retired.</summary>
internal sealed class CarveScanResult : IDisposable, IAsyncDisposable
{
    private FileStream[]? _owners;

    /// <summary>Takes ownership of successful nonempty inputs and copies the completed metadata collections.</summary>
    /// <param name="sources">Successful containers, including empty filtered results for accounting.</param>
    /// <param name="failures">Expected per-container failures in discovery order.</param>
    /// <param name="owners">Original streams retained for the recovered ranges; ownership transfers on return.</param>
    /// <param name="inputRoot">The captured full directory input, or null for a directly selected file.</param>
    internal CarveScanResult(IReadOnlyList<CarveSourceResult> sources, IReadOnlyList<CarveScanFailure> failures,
        IReadOnlyList<FileStream> owners, string? inputRoot = null)
    {
        Sources = Array.AsReadOnly(sources.ToArray());
        Failures = Array.AsReadOnly(failures.ToArray());
        _owners = owners.ToArray();
        InputRoot = inputRoot;
    }

    /// <summary>Gets the original directory for relative output planning, without probing a potentially replaced pathname.</summary>
    internal string? InputRoot { get; }

    /// <summary>Gets successful containers and their immutable filtered recovery evidence in discovery order.</summary>
    internal IReadOnlyList<CarveSourceResult> Sources { get; }

    /// <summary>Gets expected source failures without discarding other containers' successful findings.</summary>
    internal IReadOnlyList<CarveScanFailure> Failures { get; }

    /// <summary>Closes every retained input once; consumers must already have drained admitted exports.</summary>
    /// <exception cref="AggregateException">One or more input releases fail after every owner has been attempted.</exception>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "S3877",
        Justification = "Every handle is released before cleanup failures are reported to the owning workflow; silently ignoring failed input retirement would hide resource failures.")]
    public void Dispose()
    {
        var owners = Interlocked.Exchange(ref _owners, null);
        if (owners is null) return;
        List<Exception>? failures = null;
        foreach (var owner in owners)
        {
            try { owner.Dispose(); }
            catch (Exception error) { (failures ??= []).Add(error); }
        }
        if (failures is not null) throw new AggregateException("Recovery source cleanup failed.", failures);
    }

    /// <summary>Asynchronously closes every retained input once after consumers have drained admitted exports.</summary>
    /// <returns>Completion after all independent owners have been released.</returns>
    /// <exception cref="AggregateException">One or more input releases fail after every owner has been attempted.</exception>
    public async ValueTask DisposeAsync()
    {
        var owners = Interlocked.Exchange(ref _owners, null);
        if (owners is null) return;
        List<Exception>? failures = null;
        foreach (var owner in owners)
        {
            try { await owner.DisposeAsync().ConfigureAwait(false); }
            catch (Exception error) { (failures ??= []).Add(error); }
        }
        if (failures is not null) throw new AggregateException("Recovery source cleanup failed.", failures);
    }
}
