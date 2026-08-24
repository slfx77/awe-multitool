using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AweMultitool;

/// <summary>
/// Drives an export panel's progress bar and status line, so a tab supplies only the bytes.
/// </summary>
/// <remarks>
/// The controls are constructor state rather than parameters, which keeps <see cref="RunAsync"/> to a
/// signature worth reading. It also owns the one thing easy to forget in a hand-written export: hiding
/// the progress bar again when the run throws.
/// </remarks>
internal sealed class ExportRun(ProgressBar progress, TextBlock status) : IDisposable
{
    private CancellationTokenSource? _cts;
    private bool _disposed;

    /// <summary>True while a run is in flight, so a tab can show its cancel button.</summary>
    public bool IsRunning => _cts is not null;

    /// <summary>
    /// Writes every item off the UI thread, ticking the bar between them.
    /// </summary>
    /// <param name="items">What to write. Group these by container before calling; see the remarks.</param>
    /// <param name="noun">Singular name for the thing being written, e.g. <c>texture</c>.</param>
    /// <param name="writeOne">Returns true when the item produced a file.</param>
    /// <remarks>
    /// This iterates an opaque list and never opens a file itself. Batching reads — one open handle per
    /// container across a run of items — belongs to the caller, because only it knows which items share
    /// a source. Exporting 1614 canvases without that reopens containers 1614 times.
    /// </remarks>
    public async Task<int> RunAsync<T>(
        IReadOnlyList<T> items, string noun, Func<T, CancellationToken, bool> writeOne)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(writeOne);

        Cancel();
        var cts = new CancellationTokenSource();
        _cts = cts;

        progress.Value = 0;
        progress.Maximum = Math.Max(items.Count, 1);
        progress.Visibility = Visibility.Visible;
        status.Text = $"Writing {items.Count} {noun}(s)…";

        var written = 0;
        try
        {
            written = await RunCoreAsync(items, writeOne, cts.Token);
            status.Text = $"Wrote {written} of {items.Count} {noun}(s).";
        }
        catch (OperationCanceledException)
        {
            status.Text = $"Cancelled after {written} {noun}(s).";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                      or InvalidDataException or ArgumentException)
        {
            status.Text = $"Export failed: {ex.Message}";
        }
        finally
        {
            progress.Visibility = Visibility.Collapsed;
            _cts = null;
            cts.Dispose();
        }

        return written;
    }

    public void Cancel()
    {
        _cts?.Cancel();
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

    private async Task<int> RunCoreAsync<T>(
        IReadOnlyList<T> items, Func<T, CancellationToken, bool> writeOne, CancellationToken token)
    {
        var written = 0;

        foreach (var item in items)
        {
            token.ThrowIfCancellationRequested();

            if (await Task.Run(() => writeOne(item, token), token))
            {
                written++;
            }

            progress.Value += 1;
        }

        return written;
    }
}
