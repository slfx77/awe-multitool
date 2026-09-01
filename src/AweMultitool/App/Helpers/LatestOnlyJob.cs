namespace AweMultitool;

/// <summary>
/// Runs one background job at a time on behalf of a tab, and guarantees a superseded job's result is
/// never applied.
/// </summary>
/// <remarks>
/// <para>
/// Every browser tab has the same problem: a selection starts work, the user clicks something else,
/// and the first job finishes last. Getting that wrong shows the previous selection's content under
/// the current selection's name, which looks like a decoding bug rather than a race.
/// </para>
/// <para>
/// Two orderings make it correct, and both are easy to drop when hand-writing this per tab. The
/// replacement is <b>published before</b> the previous one is cancelled, so an older job resuming from
/// its await cannot see itself as current. And the result is applied only after re-checking that this
/// job is still the current one — cancelling a token does nothing to a continuation that is already
/// past its await.
/// </para>
/// </remarks>
internal sealed class LatestOnlyJob : IDisposable
{
    private CancellationTokenSource? _current;
    private bool _disposed;

    /// <summary>
    /// Runs <paramref name="work"/> off the UI thread, then <paramref name="apply"/> on the calling
    /// context — but only if no newer job has started in the meantime.
    /// </summary>
    /// <param name="work">Runs on a thread-pool thread.</param>
    /// <param name="apply">Runs on the UI thread; skipped entirely when this job is superseded.</param>
    public async Task RunAsync<T>(Func<CancellationToken, T> work, Action<T> apply)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(apply);

        var (cts, token) = await BeginAsync();
        if (token.IsCancellationRequested)
        {
            return;
        }

        try
        {
            var result = await Task.Run(() => work(token), token);

            if (!token.IsCancellationRequested && ReferenceEquals(Volatile.Read(ref _current), cts))
            {
                apply(result);
            }
        }
        catch (OperationCanceledException)
        {
            // A superseded selection is not an error; anything else reaches the caller's handler.
        }
        catch (Exception) when (token.IsCancellationRequested ||
                                !ReferenceEquals(Volatile.Read(ref _current), cts))
        {
            // Work that does not observe cancellation can still fail after it has been replaced.
            // That failure belongs to the superseded request and must not disturb the current UI.
        }
    }

    /// <summary>Cancels whatever is running without starting anything new.</summary>
    public void Cancel()
    {
        var previous = Interlocked.Exchange(ref _current, null);
        previous?.Cancel();
        previous?.Dispose();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Cancel();
    }

    private async Task<(CancellationTokenSource Source, CancellationToken Token)> BeginAsync()
    {
        var cts = new CancellationTokenSource();

        // Publish first: a job resuming from its await compares against this field, so replacing it
        // before cancelling is what stops an older result from being applied over a newer one.
        var previous = Interlocked.Exchange(ref _current, cts);
        if (previous is not null)
        {
            await previous.CancelAsync();
            previous.Dispose();
        }

        // Disposal can land between the exchange above and here, and the job must not start.
        if (_disposed)
        {
            await cts.CancelAsync();
        }

        return (cts, cts.Token);
    }
}
