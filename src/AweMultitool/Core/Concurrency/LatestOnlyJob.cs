namespace AweMultitool;

/// <summary>
///     Runs one background job at a time on behalf of a consumer, and guarantees a superseded job's
///     result is never applied.
/// </summary>
/// <remarks>
///     The replacement is published before the previous operation is cancelled. Each invocation owns
///     and disposes its own token source; no newer invocation may dispose state an older invocation is
///     still inspecting.
/// </remarks>
internal sealed class LatestOnlyJob : IDisposable
{
    private readonly object _gate = new();
    private CancellationTokenSource? _current;
    private bool _disposed;

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            var current = _current;
            _current = null;
            current?.Cancel();
        }
    }

    /// <summary>
    ///     Runs <paramref name="work" /> off the calling thread, then invokes <paramref name="apply" /> on
    ///     the captured context, but only if no newer job has started in the meantime.
    /// </summary>
    public Task RunAsync<T>(Func<CancellationToken, T> work, Action<T> apply) => RunAsync(work, apply, CancellationToken.None);

    /// <summary>Runs a latest-only job linked to an owning source lifetime.</summary>
    public async Task RunAsync<T>(Func<CancellationToken, T> work, Action<T> apply, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(apply);

        CancellationTokenSource cts;
        CancellationToken token;
        lock (_gate)
        {
            cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            token = cts.Token;

            // Publish first: an older continuation must see the replacement before its cancellation
            // callback can let that continuation resume.
            var previous = _current;
            _current = cts;
            previous?.Cancel();
            if (_disposed)
            {
                cts.Cancel();
            }
        }

        try
        {
            if (token.IsCancellationRequested)
            {
                return;
            }

            var result = await Task.Run(() => work(token), token);

            lock (_gate)
            {
                if (!token.IsCancellationRequested && ReferenceEquals(_current, cts))
                {
                    apply(result);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // A superseded selection is not an error; anything else reaches the caller's handler.
        }
        catch (Exception) when (token.IsCancellationRequested || !IsCurrent(cts))
        {
            // Work that does not observe cancellation can still fail after it has been replaced.
            // That failure belongs to the superseded request and must not disturb the current UI.
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_current, cts))
                {
                    _current = null;
                }

                cts.Dispose();
            }
        }
    }

    /// <summary>Cancels whatever is running without starting anything new.</summary>
    public void Cancel()
    {
        lock (_gate)
        {
            var current = _current;
            _current = null;
            current?.Cancel();
        }
    }

    private bool IsCurrent(CancellationTokenSource cts)
    {
        lock (_gate)
        {
            return ReferenceEquals(_current, cts);
        }
    }
}
