namespace AweMultitool;

/// <summary>
///     Coordinates background or context-bound preparation and prevents a superseded request from
///     publishing. Cancellation-ignoring predecessors may continue until their preparation finishes.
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

    /// <summary>Prevents future work and cancels the current request without disposing a token source still owned by its invocation.</summary>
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

    /// <summary>Prepares a result on a worker thread and applies it on the captured context only while this request remains current.</summary>
    /// <typeparam name="T">The prepared result type.</typeparam>
    /// <param name="work">Synchronous preparation that may observe cancellation.</param>
    /// <param name="apply">Publication callback for the current result.</param>
    /// <returns>Completion after preparation and any current publication; cancellation and obsolete failures are suppressed.</returns>
    /// <exception cref="ArgumentNullException">A callback is null.</exception>
    /// <remarks>Other preparation or publication failures propagate while the request remains current.</remarks>
    public Task RunAsync<T>(Func<CancellationToken, T> work, Action<T> apply) => RunAsync(work, apply, CancellationToken.None);

    /// <summary>Runs worker-thread preparation linked to an owning source lifetime.</summary>
    /// <typeparam name="T">The prepared result type.</typeparam>
    /// <param name="work">Synchronous preparation run through <see cref="Task.Run(Action, CancellationToken)"/>.</param>
    /// <param name="apply">Publication callback invoked on the captured context only for the current uncanceled result.</param>
    /// <param name="cancellationToken">The owning source lifetime, in addition to replacement and disposal cancellation.</param>
    /// <returns>Completion after preparation and any current publication; cancellation and obsolete failures are suppressed.</returns>
    /// <exception cref="ArgumentNullException">A callback is null.</exception>
    /// <remarks>Other preparation or publication failures propagate while the request remains current.</remarks>
    public async Task RunAsync<T>(Func<CancellationToken, T> work, Action<T> apply, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(apply);
        await RunCoreAsync(token => Task.Run(() => work(token), token), apply, cancellationToken);
    }

    /// <summary>Admits asynchronous preparation before invoking it on the calling context, then publishes only the current result.</summary>
    /// <typeparam name="T">The prepared result type.</typeparam>
    /// <param name="prepare">Preparation that begins inline and may await context-bound work without blocking the caller.</param>
    /// <param name="apply">Publication callback invoked on the captured context only for the current uncanceled result.</param>
    /// <param name="cancellationToken">Optional owning lifetime; direct-file callers may retain ownership independently of an explored source.</param>
    /// <returns>Completion after preparation and any current publication; cancellation and obsolete failures are suppressed.</returns>
    /// <exception cref="ArgumentNullException">A callback is null.</exception>
    /// <remarks>Other preparation or publication failures propagate while the request remains current. Preparation owns its own context choices after awaiting.</remarks>
    public Task RunOnContextAsync<T>(Func<CancellationToken, Task<T>> prepare, Action<T> apply,
        CancellationToken cancellationToken = default) => RunCoreAsync(prepare, apply, cancellationToken);

    /// <summary>Owns one request's admission, cancellation, current-result check and token cleanup for both preparation paths.</summary>
    /// <typeparam name="T">The prepared result type.</typeparam>
    /// <param name="prepare">Preparation invoked after publishing the replacement request and cancelling its predecessor.</param>
    /// <param name="apply">Publication callback retained until this request finishes.</param>
    /// <param name="cancellationToken">Optional external lifetime linked to this request.</param>
    /// <returns>Completion after preparation, conditional publication and token-source disposal.</returns>
    /// <exception cref="ArgumentNullException">A callback is null.</exception>
    /// <remarks>Cancellation and failures from obsolete requests are suppressed. Other current failures propagate.</remarks>
    private async Task RunCoreAsync<T>(Func<CancellationToken, Task<T>> prepare, Action<T> apply,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(prepare);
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

            var result = await prepare(token);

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

    /// <summary>Checks whether an invocation still owns publication rights under the admission lock.</summary>
    /// <param name="cts">The token source owned by that invocation.</param>
    /// <returns>Whether no replacement, cancellation or disposal has removed this invocation.</returns>
    private bool IsCurrent(CancellationTokenSource cts)
    {
        lock (_gate)
        {
            return ReferenceEquals(_current, cts);
        }
    }
}
