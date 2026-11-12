// SPDX-License-Identifier: 0BSD
using System.Runtime.ExceptionServices;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Admits an existing Granny preview after its existing lifetime owns the input and retryable header cursors.</summary>
internal sealed class GrannyPreviewMemoryReader(IModelSourceReader reader, ModelMemoryGate gate,
    ModelMemoryEstimate fallback) : IModelSourceReader
{
    /// <inheritdoc />
    public string FormatId => reader.FormatId;
    /// <inheritdoc />
    public bool SupportsInspectionWithoutPixelDecoding => reader.SupportsInspectionWithoutPixelDecoding;
    /// <inheritdoc />
    public ModelProbeResult Probe(ModelSourceCandidate candidate) => reader.Probe(candidate);

    /// <summary>Uses only bounded header observations before the existing gate, then delegates complete model preparation.</summary>
    public ModelReadResult Read(ModelSourceItem item, ModelReadContext context, CancellationToken cancellationToken)
    {
        if (context.CacheScope is not AseModelReadCache cache || context.Purpose != ModelReadPurpose.Preview)
            throw new InvalidOperationException("Granny preview memory admission requires its original preview read cache.");
        var plan = GrannyPreviewMemoryPlan.TryCreateAsync(context, cancellationToken, gate).GetAwaiter().GetResult();
        cache.SetPreviewMemoryPlan(plan);
        var run = gate.RunAsync(plan?.Estimate ?? fallback,
            token => Task.FromResult(reader.Read(item, context, token)), cancellationToken).GetAwaiter().GetResult();
        if (run.Failure is { } failure) ExceptionDispatchInfo.Capture(failure).Throw();
        cancellationToken.ThrowIfCancellationRequested();
        if (run.MemoryPressure || !run.Admitted)
            throw new IOException("The selected model appearance could not retain the existing memory admission reserve.");
        return run.Result ?? throw new OperationCanceledException("Model appearance preparation stopped before completion.", cancellationToken);
    }
}
