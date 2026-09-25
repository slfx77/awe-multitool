using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Core.Operations;

/// <summary>Scans independent OMT inputs away from native controls while retaining exact files for later export.</summary>
internal sealed class CarveScanOperation : IExecutableOperation<CarveScanRequest, CarveScanResult>
{
    /// <summary>Discovers and scans captured inputs without creating an output directory or changing browser state.</summary>
    /// <param name="request">The independent file or folder and immutable recovery filters.</param>
    /// <param name="cancellationToken">Cancels discovery, bounded source reads and result publication.</param>
    /// <returns>Caller-owned successful input handles and expected per-container failures.</returns>
    /// <exception cref="ArgumentException">The request has an empty input path.</exception>
    /// <exception cref="FileNotFoundException">The independent input does not exist.</exception>
    /// <exception cref="InvalidDataException">A directly selected file is not an OMT container.</exception>
    /// <exception cref="OperationCanceledException">Cancellation closes every source before any result transfers.</exception>
    /// <remarks>Directory traversal and unexpected failures propagate after cleanup. Expected input and unsupported-format failures are retained per container; successful earlier scans remain available. File replacement cannot retarget exports because retained streams allow reads and deletion, but deny write sharing.</remarks>
    public Task<CarveScanResult> ExecuteAsync(CarveScanRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.Run(() => Scan(request, cancellationToken), cancellationToken);
    }

    /// <summary>Transfers retained streams only after the entire discovery pass completes successfully.</summary>
    /// <param name="request">The original independent input and candidate selection policy.</param>
    /// <param name="token">Cancellation checked before lookup, for each input and before ownership transfer.</param>
    /// <returns>The completed scan owner; any failed or empty file has already been closed.</returns>
    private static CarveScanResult Scan(CarveScanRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Input);
        var input = Path.GetFullPath(request.Input);
        var isDirectory = Directory.Exists(input);
        if (!isDirectory && !File.Exists(input))
            throw new FileNotFoundException($"Recovery input was not found: {request.Input}", input);
        IEnumerable<string> files = isDirectory
            ? Directory.EnumerateFiles(input, "*.omt", SearchOption.AllDirectories) : [input];
        var sources = new List<CarveSourceResult>();
        var failures = new List<CarveScanFailure>();
        var owners = new List<FileStream>();
        try
        {
            Span<byte> header = stackalloc byte[8];
            using var discovered = files.GetEnumerator();
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (!discovered.MoveNext()) break;
                var file = discovered.Current;
                token.ThrowIfCancellationRequested();
                FileStream? source = null;
                var invalidDirectInput = false;
                try
                {
                    source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                    var read = source.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
                    source.Position = 0;
                    token.ThrowIfCancellationRequested();
                    if (!OmtFile.IsOmt(header[..read]))
                    {
                        if (!isDirectory)
                        {
                            invalidDirectInput = true;
                            throw new InvalidDataException($"Recovery input is not an OMT container: {file}");
                        }
                        continue;
                    }

                    var scanned = CarveContainerScan.Scan(source, request.Kind, request.IncludeAll,
                        cancellationToken: token);
                    sources.Add(new CarveSourceResult(file, source, scanned));
                    if (scanned.Assets.Count > 0)
                    {
                        owners.Add(source);
                        source = null;
                    }
                }
                catch (Exception error) when (!invalidDirectInput && error is
                    InvalidDataException or IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    failures.Add(new CarveScanFailure(file, error));
                }
                finally { source?.Dispose(); }
            }

            token.ThrowIfCancellationRequested();
            return new CarveScanResult(sources, failures, owners, isDirectory ? input : null);
        }
        catch (Exception failure)
        {
            List<Exception>? cleanupFailures = null;
            foreach (var owner in owners)
            {
                try { owner.Dispose(); }
                catch (Exception cleanup) { (cleanupFailures ??= []).Add(cleanup); }
            }
            if (cleanupFailures is not null)
            {
                cleanupFailures.Insert(0, failure);
                throw new AggregateException("Recovery scan failed and source cleanup reported additional failures.",
                    cleanupFailures);
            }
            throw;
        }
    }
}
