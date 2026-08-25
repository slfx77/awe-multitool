using System.Collections.Concurrent;
using AweMultitool.Core.Formats.Canvas;
using Microsoft.UI.Dispatching;

namespace AweMultitool;

/// <summary>
/// Decodes gallery thumbnails in the background, newest request first, one container at a time.
/// </summary>
/// <remarks>
/// <para>
/// A container can hold 340 canvases, so decoding them all up front is out of the question and
/// decoding them in list order is worse than useless — after a fling-scroll the tiles the user is
/// looking at are the ones requested last. Requests therefore go on a stack, not a queue.
/// </para>
/// <para>
/// Three things guard against showing the wrong image. Selecting a container starts a new
/// <i>session</i> and cancels the old one; the worker only touches its own session's state; and the
/// callback that finally attaches a bitmap re-checks both that its session is still current and that
/// the tile is still on screen. That last check is the one that matters — cancelling a token does
/// nothing to a dispatcher callback that has already been queued.
/// </para>
/// </remarks>
internal sealed class ThumbnailLoader : IDisposable
{
    private readonly DispatcherQueue _dispatcher;
    private readonly int _cellPixels;
    private readonly double _deviceScale;
    private Session? _session;
    private bool _disposed;

    public ThumbnailLoader(DispatcherQueue dispatcher, int cellPixels, double deviceScale)
    {
        _dispatcher = dispatcher;
        _cellPixels = cellPixels;
        _deviceScale = deviceScale;
    }

    /// <summary>
    /// Abandons the previous session and starts one reading through <paramref name="source"/>.
    /// </summary>
    /// <remarks>
    /// The session used to hold one container's bytes, which quietly assumed every tile in a source
    /// came from the same place. A texture source carries that assumption in its own type instead: a
    /// container source holds the bytes, the loose source holds nothing, and a mixed listing takes a
    /// cache.
    /// </remarks>
    public void BeginSession(ITextureSource source)
    {
        var session = new Session(source);

        // Publish before cancelling, so a worker checking whether it is current cannot see the old
        // session as the live one.
        var previous = Interlocked.Exchange(ref _session, session);
        previous?.Dispose();

        if (_disposed)
        {
            session.Dispose();
            return;
        }

        session.Start(this);
    }

    /// <summary>Queues a realized tile. UI thread only.</summary>
    public void Request(CanvasGalleryItem item)
    {
        if (item.IsRequested || item.Thumbnail is not null)
        {
            return;
        }

        var session = Volatile.Read(ref _session);
        if (session is null)
        {
            return;
        }

        item.IsRequested = true;
        session.Pending.Push(item);
        session.Signal.Release();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Interlocked.Exchange(ref _session, null)?.Dispose();
    }

    private void Work(Session session)
    {
        while (!session.Token.IsCancellationRequested)
        {
            try
            {
                session.Signal.Wait(session.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (!session.Pending.TryPop(out var item))
            {
                continue;
            }

            // The tile may have scrolled away between being queued and being reached.
            if (!item.IsRealized)
            {
                item.IsRequested = false;
                continue;
            }

            Render(session, item);
        }
    }

    private void Render(Session session, CanvasGalleryItem item)
    {
        byte[]? bgra = null;
        var width = 0;
        var height = 0;

        try
        {
            var fitted = CanvasThumbnailer.Fit(session.Source.Decode(item.Reference), _cellPixels);
            width = fitted.Width;
            height = fitted.Height;
            bgra = BitmapHelper.ToPremultipliedBgra(fitted.Rgba);
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException
                                      or OverflowException or IOException
                                      or IndexOutOfRangeException or ArgumentOutOfRangeException)
        {
            // One unreadable chunk must not end the session; the tile shows a broken marker.
        }

        if (session.Token.IsCancellationRequested)
        {
            return;
        }

        _dispatcher.TryEnqueue(() =>
        {
            // Both checks are required: the session may have been replaced, and the tile may have
            // been recycled, since this callback was queued.
            if (!ReferenceEquals(Volatile.Read(ref _session), session) || !item.IsRealized)
            {
                item.IsRequested = false;
                return;
            }

            item.SetThumbnail(
                bgra is null ? null : BitmapHelper.CreateFromBgra(width, height, bgra), _deviceScale);
        });
    }

    /// <summary>One source's worth of decoding, cancelled as a unit.</summary>
    private sealed class Session : IDisposable
    {
        private readonly CancellationTokenSource _cts = new();

        public Session(ITextureSource source) => Source = source;

        public ITextureSource Source { get; }

        public ConcurrentStack<CanvasGalleryItem> Pending { get; } = new();

        public SemaphoreSlim Signal { get; } = new(0);

        public CancellationToken Token => _cts.Token;

        public void Start(ThumbnailLoader owner) =>
            Task.Factory.StartNew(
                () => owner.Work(this),
                _cts.Token,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);

        public void Dispose()
        {
            _cts.Cancel();

            // Releasing wakes the worker so it observes cancellation instead of blocking forever.
            Signal.Release();
            _cts.Dispose();
        }
    }
}
