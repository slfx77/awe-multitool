// SPDX-License-Identifier: 0BSD
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Models.Export;

namespace AweMultitool.Core.Operations;

/// <summary>Keeps failed model readers ahead of their original source prerequisites until explicit retirement succeeds.</summary>
/// <remarks>The existing export job drains all users before disposal. This adapter creates no jobs or retry loop.</remarks>
internal sealed class ModelExportInputOwner : IAsyncDisposable
{
    private readonly Lock _gate = new();
    private readonly MediaInputOwner _sources;
    private MediaInputOwner? _retirement;
    private bool _captured;
    private bool _closed;

    /// <summary>Takes the original source prerequisites in dependency order without acquiring replacement leases.</summary>
    /// <param name="sourceOwners">Optional borrowing adapter first, followed by the original folder owner or browser lease.</param>
    internal ModelExportInputOwner(params IAsyncDisposable[] sourceOwners) => _sources = new(sourceOwners);

    /// <summary>Retains the actual failed reader/cache handles before completion observers can throw.</summary>
    /// <param name="result">The finished conversion whose remaining handles precede original source release.</param>
    internal void Capture(ModelConvertResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var resources = new List<IAsyncDisposable>();
        foreach (var item in result.Items)
        {
            if (item.UnretiredInput is { } input) resources.Add(input);
            if (item.UnretiredCache is { } cache) resources.Add(cache);
        }
        CaptureReturnedResources(resources);
    }

    /// <summary>Captures one bounded conversion's remaining dependencies without retrying any completed release.</summary>
    /// <param name="resources">Reader and cache owners returned by the finished conversion, in release order.</param>
    /// <exception cref="InvalidOperationException">A result was already captured.</exception>
    /// <exception cref="ObjectDisposedException">Retirement has already started.</exception>
    internal void CaptureReturnedResources(IEnumerable<IAsyncDisposable> resources)
    {
        ArgumentNullException.ThrowIfNull(resources);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            if (_captured) throw new InvalidOperationException("Model export input ownership already captured its result.");
            _retirement = new MediaInputOwner([.. resources, _sources]);
            _captured = true;
        }
    }

    /// <summary>Attempts ordered cleanup once, preserving failed prerequisites for an explicit subsequent call.</summary>
    /// <returns>The shared active retirement attempt; original sources release only after every dependent succeeds.</returns>
    public ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            _closed = true;
            _retirement ??= new MediaInputOwner(_sources);
            return _retirement.DisposeAsync();
        }
    }
}
