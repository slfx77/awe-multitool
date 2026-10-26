// SPDX-License-Identifier: 0BSD
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Inspection;
using Slfx77.Multitool.Core.Models.Inspection.Dump;
using Slfx77.Multitool.Media.Blender.Operations;

namespace AweMultitool.Core.Operations;

/// <summary>Keeps failed model readers ahead of their original source prerequisites until explicit retirement succeeds.</summary>
/// <remarks>Existing export jobs and source checks drain their users before disposal. This adapter creates no jobs or retry loop.</remarks>
internal sealed class ModelExportInputOwner : IAsyncDisposable
{
    private readonly Lock _gate = new();
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213",
        Justification = "DisposeAsync retires _sources through the ordered _retirement owner after dependent readers and caches, retaining failed cleanup for retry.")]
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

    /// <summary>Retains failed package readers before publication observers run or original sources retire.</summary>
    /// <param name="result">The package result, including independently reported publication and cleanup outcomes.</param>
    internal void Capture(ModelPackageResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        CaptureReturnedResources(result.UnretiredInput, result.UnretiredCache);
    }

    /// <summary>Retains failed JSON readers before status checks abort staged publication.</summary>
    /// <param name="result">The original dump result; capturing its handles does not change its failure or publication eligibility.</param>
    internal void Capture(ModelDumpResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        CaptureReturnedResources(result.UnretiredInput, result.UnretiredCache);
    }

    /// <summary>Retains failed inspection readers before metadata presentation or original source retirement.</summary>
    /// <param name="result">The original inspection result, including independent processing and cleanup diagnostics.</param>
    internal void Capture(ModelInfoResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        CaptureReturnedResources(result.UnretiredInput, result.UnretiredCache);
    }

    /// <summary>Captures one bounded export's remaining dependencies without retrying any completed release.</summary>
    /// <param name="resources">Reader and cache owners returned by the finished export, in release order.</param>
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

    /// <summary>Places only unfinished reader and cache handles ahead of the original source prerequisites.</summary>
    /// <param name="input">The failed input owner, or null after successful retirement.</param>
    /// <param name="cache">The failed cache owner, or null after successful retirement.</param>
    private void CaptureReturnedResources(IAsyncDisposable? input, IAsyncDisposable? cache)
    {
        var resources = new List<IAsyncDisposable>(2);
        if (input is not null) resources.Add(input);
        if (cache is not null) resources.Add(cache);
        CaptureReturnedResources(resources);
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
