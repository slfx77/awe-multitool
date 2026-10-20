using Slfx77.Multitool.Core.Media;

namespace AweMultitool.Core.Operations;

/// <summary>Retains one materialized image and its source lease until every admitted frame or mip decode has stopped.</summary>
/// <remarks>The existing latest-only UI job chooses publication. This adapter admits one decoder at a time;
/// canceled queued reads allocate no pixels. It keeps no decoded subresource cache and never changes original-entry export bytes.</remarks>
internal sealed class ArchiveImagePreviewInput : IAsyncDisposable
{
    private readonly Lock _gate = new();
    private readonly ArchivePreviewRequest _request;
    private readonly MediaInputOwner _owner;
    private readonly CancellationTokenSource _lifetime;
    private readonly SemaphoreSlim _decode = new(1, 1);
    private readonly Func<ArchivePreviewRequest, CancellationToken, Task<ArchivePreviewResult>> _prepare;
    private readonly List<Task> _reads = [];
    private Task? _retirement;
    private bool _closed;

    /// <summary>Takes ordered input prerequisites after validating the borrowed decode policy.</summary>
    /// <param name="request">The immutable prepared path and image limits, with no native-media inspector.</param>
    /// <param name="owner">The shared owner of the prepared file followed by its original source lease.</param>
    /// <param name="sourceCancellation">The existing source snapshot's cancellation signal.</param>
    /// <param name="prepare">An executable decoder, or the registered archive preview operation when omitted.</param>
    internal ArchiveImagePreviewInput(ArchivePreviewRequest request, MediaInputOwner owner,
        Func<ArchivePreviewRequest, CancellationToken, Task<ArchivePreviewResult>>? prepare = null,
        CancellationToken sourceCancellation = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(owner);
        _request = request;
        _owner = owner;
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(sourceCancellation);
        _prepare = prepare ?? AweOperations.PrepareArchivePreviewAsync;
    }

    /// <summary>Admits one borrowed read before invoking preparation, retaining its input through completion.</summary>
    /// <param name="level">The requested nonnegative authored DDS level.</param>
    /// <param name="cancellationToken">The latest-only job's cancellation signal.</param>
    /// <returns>Owned selected pixels, or the current read's original failure.</returns>
    /// <exception cref="ObjectDisposedException">Input retirement has started.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The requested level is negative.</exception>
    internal Task<ArchivePreviewResult> ReadLevelAsync(int level, CancellationToken cancellationToken)
        => ReadSubresourceAsync(level, 0, cancellationToken);

    /// <summary>Admits a combined frame/mip choice through the same serialized decoder and retirement barrier.</summary>
    /// <param name="level">The nonnegative authored DDS level, or zero for an ordinary image.</param>
    /// <param name="frameIndex">The nonnegative ordinary image frame, or zero for DDS.</param>
    /// <param name="cancellationToken">The latest-only image-selection lifetime.</param>
    /// <returns>Owned selected pixels after all reads stop, or the original failure.</returns>
    /// <exception cref="ObjectDisposedException">Input retirement has started.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Either selection is negative.</exception>
    internal Task<ArchivePreviewResult> ReadSubresourceAsync(int level, int frameIndex, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(level);
        ArgumentOutOfRangeException.ThrowIfNegative(frameIndex);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            var completion = new TaskCompletionSource<ArchivePreviewResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            _reads.RemoveAll(static read => read.IsCompleted);
            _reads.Add(completion.Task);
            _ = ReadObservedAsync(level, frameIndex, completion, cancellationToken);
            return completion.Task;
        }
    }

    /// <summary>Contains synchronous and asynchronous decode failures after publishing the read's retirement barrier.</summary>
    /// <param name="level">Selected authored level.</param><param name="token">Selection cancellation.</param>
    /// <param name="frameIndex">Selected ordinary frame from the same immutable source.</param>
    /// <param name="completion">Already retained operation completion.</param>
    private async Task ReadObservedAsync(int level, int frameIndex, TaskCompletionSource<ArchivePreviewResult> completion, CancellationToken token)
    {
        try
        {
            ArchivePreviewResult result;
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, token))
            {
                linked.Token.ThrowIfCancellationRequested();
                var request = new ArchivePreviewRequest(_request.PreparedPath, _request.MaximumPreviewPixels,
                    maximumImageBytes: _request.MaximumImageBytes, mipLevel: level, frameIndex: frameIndex,
                    maximumImageFrames: _request.MaximumImageFrames, maximumDecodedFrameBytes: _request.MaximumDecodedFrameBytes);
                await _decode.WaitAsync(linked.Token).ConfigureAwait(false);
                try
                {
                    linked.Token.ThrowIfCancellationRequested();
                    result = await _prepare(request, linked.Token).ConfigureAwait(false);
                }
                finally { _decode.Release(); }
                linked.Token.ThrowIfCancellationRequested();
            }
            completion.SetResult(result);
        }
        catch (OperationCanceledException error) { completion.SetCanceled(error.CancellationToken); }
        catch (Exception error) { completion.SetException(error); }
    }

    /// <summary>Closes read admission, cancels and drains decoders, then releases the prepared file and original source in order.</summary>
    /// <returns>The shared retirement attempt; failed prerequisite release can be retried without reopening reads.</returns>
    /// <remarks>Decode failures belong to their read tasks and do not prevent input cleanup. Cancellation callback and
    /// prerequisite-release failures remain observable on this retirement task. Independent failures are aggregated;
    /// a sole failure retains its original exception identity. Explicit retry does not replay earlier failures.</remarks>
    public ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            _closed = true;
            if (_retirement is null || _retirement.IsFaulted || _retirement.IsCanceled)
            {
                var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _retirement = completion.Task;
                _ = RetireObservedAsync(_reads.ToArray(), completion);
            }
            return new ValueTask(_retirement);
        }
    }

    /// <summary>Drains all published reads even when source-cancellation callbacks fail.</summary>
    /// <param name="reads">The fixed admitted read set after admission closes.</param>
    /// <param name="completion">The already published cleanup marker.</param>
    private async Task RetireObservedAsync(Task[] reads, TaskCompletionSource completion)
    {
        try
        {
            Exception? failure = null;
            try { await _lifetime.CancelAsync().ConfigureAwait(false); }
            catch (Exception cancellationFailure) { failure = cancellationFailure; }

            // Each caller observes its decode failure; retirement waits for every reader before release.
            await Task.WhenAll(reads).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            try { await _owner.DisposeAsync().ConfigureAwait(false); }
            catch (Exception ownerFailure)
            {
                failure = failure is null ? ownerFailure
                    : new AggregateException("Image preview cancellation and input retirement both failed.",
                        failure, ownerFailure);
            }
            if (failure is not null)
            {
                completion.SetException(failure);
                return;
            }
            _decode.Dispose();
            _lifetime.Dispose();
            completion.SetResult();
        }
        catch (Exception error) { completion.SetException(error); }
    }
}
