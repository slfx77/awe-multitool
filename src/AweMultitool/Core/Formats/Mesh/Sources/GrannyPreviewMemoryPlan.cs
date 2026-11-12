// SPDX-License-Identifier: 0BSD
using System.Runtime.ExceptionServices;
using AweMultitool.Core.Formats.Canvas;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Retains exact original Granny preview bounds alongside an explained memory reservation.</summary>
internal sealed class GrannyPreviewMemoryPlan
{
    private readonly Dictionary<AssetReference, Gr2SourceFootprint> _sources;
    private readonly ModelMemoryGate? _gate;
    private readonly Dictionary<AssetReference, long> _externalWork = [];
    private readonly long _preparedAllowance;

    private GrannyPreviewMemoryPlan(Dictionary<AssetReference, Gr2SourceFootprint> sources, ModelMemoryEstimate estimate,
        ModelMemoryGate? gate)
    {
        _sources = sources;
        Estimate = estimate;
        _preparedAllowance = estimate.CompanionBytes;
        _gate = gate;
    }

    /// <summary>The existing Shared admission estimate with its unchanged minimum and execution reserve.</summary>
    internal ModelMemoryEstimate Estimate { get; private set; }

    /// <summary>Prevents optional-content recovery from treating unavailable memory observations as missing artwork or animation.</summary>
    internal bool AdmissionFailed { get; private set; }

    /// <summary>Observes all selected original headers without decoding payloads or taking source ownership.</summary>
    /// <returns>A complete plan, or null when any original cannot provide bounded content-based evidence.</returns>
    internal static async Task<GrannyPreviewMemoryPlan?> TryCreateAsync(ModelReadContext context, CancellationToken token,
        ModelMemoryGate? gate = null)
    {
        if (context.Purpose != ModelReadPurpose.Preview || context.NativeDetail != ModelNativeDetail.Metadata ||
            context.CacheScope is not AseModelReadCache cache) return null;
        BfbbOutfitModelSource.ValidateOptions(context);
        var own = GrannyModelSourceOptions.OwnAnimation(context);
        ModelSourceItem? animation = null;
        try { animation = GrannyModelSourceOptions.ResolveAnimation(context, token); }
        catch (Exception failure) when (cache.UseInitialIdle && IsUnavailableIdle(failure))
        {
            token.ThrowIfCancellationRequested();
            cache.InitialIdleUnavailable = true;
        }
        var outfit = GrannyModelSourceOptions.ResolveCompanion(context, GrannyModelSourceOptions.BfbbOutfitSourceOption,
            GrannyModelSourceOptions.BfbbOutfitOccurrenceOption, "BFBB outfit", token);
        var sources = new Dictionary<AssetReference, Gr2SourceFootprint>();
        long originalWork = 0;
        long sectionWork = 0;
        var roles = new[] { context.Item, animation, outfit };
        for (var role = 0; role < roles.Length; role++)
        {
            token.ThrowIfCancellationRequested();
            var item = roles[role];
            if (item is null) continue;
            if (sources.TryGetValue(item.Reference, out var prior))
            {
                prior.ValidateIdentity(item);
                // The reader retains each role's separate bytes/tree even when two roles name one occurrence.
                originalWork = checked(originalWork + Math.Max(prior.EncodedBytes, prior.ExpandedBytes));
                sectionWork = checked(sectionWork + prior.ExpandedBytes);
                continue;
            }
            Gr2SourceFootprint? footprint;
            try { footprint = await Gr2SourceFootprint.TryReadAsync(item, cache, token).ConfigureAwait(false); }
            catch (Exception failure) when (role == 1 && cache.UseInitialIdle && IsUnavailableIdle(failure))
            {
                token.ThrowIfCancellationRequested();
                cache.InitialIdleUnavailable = true;
                animation = null;
                continue;
            }
            if (footprint is null)
            {
                if (role != 1 || !cache.UseInitialIdle) return null;
                cache.InitialIdleUnavailable = true;
                animation = null;
                continue;
            }
            sources.Add(item.Reference, footprint);
            originalWork = checked(originalWork + Math.Max(footprint.EncodedBytes, footprint.ExpandedBytes));
            sectionWork = checked(sectionWork + footprint.ExpandedBytes);
        }
        const long mib = 1024L * 1024;
        // Geometry, owned images and animation keep their original maxima. The complete section
        // expansion is known; external textures are admitted at the existing resolver before decoding.
        var allowance = checked(1024 * mib + (own || animation is not null ? 512 * mib : 0) +
            (outfit is not null ? 1024 * mib : 0) + sectionWork);
        var estimate = new ModelMemoryEstimate(originalWork, allowance,
            "Granny preview: 8x the sum of max(encoded bytes, declared expanded bytes) for each exact original occurrence. " +
            "The complete bounded headers and encoded extents are checked again before decompression. " +
            "Retains 512 MiB geometry and 512 MiB owned-image workspace per model role, the exact total declared section expansion, " +
            "and an independent 512 MiB prepared animation allowance when selected. External OMT canvases add their existing " +
            "dimension/row/PNG workspace estimate before pixel allocation; other image codecs retain the 768 MiB external-image and companion allowance. " +
            "Shared minimum, execution reserve and pressure monitoring are unchanged; these are estimates, not process hard limits.");
        return new GrannyPreviewMemoryPlan(sources, estimate, gate);
    }

    /// <summary>Admits a selected OMT canvas from the decoder's actual header before its pixel buffers are allocated.</summary>
    /// <remarks>Owned PNGs remain covered by each role's unchanged 512 MiB allowance. Canvas decode/encode
    /// work is sequential within one resolver, so only that role's largest transient workspace is retained here.</remarks>
    internal void AdmitCanvas(ModelSourceItem owner, CanvasInfo info, long encodedBytes, CancellationToken token)
    {
        var workspace = OmtModelCanvasBuilder.EstimateWorkingBytes(info, encodedBytes, out _, out _);
        // The original decoder retains references plus two generations of tiny RGB arrays, and
        // bounded source-palette copies. Keep 128 bytes per declared/padded entry without imposing
        // the standalone converter's narrower palette-count limit on texture preview.
        if (info.Omt is { PaletteKind: not "none" } palette)
            workspace = checked(workspace + 128L * Math.Max(palette.PaletteEntries, 256));
        AdmitExternal(owner, workspace, token);
    }

    /// <summary>Keeps the original external decoded-image and encoded-companion reservation for other codecs.</summary>
    internal void AdmitUnknownTexture(ModelSourceItem owner, CancellationToken token) =>
        AdmitExternal(owner, 768L * 1024 * 1024, token);

    /// <summary>Rechecks the complete conservative preparation estimate before increasing one role's external work.</summary>
    private void AdmitExternal(ModelSourceItem owner, long workspace, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Require(owner);
        if (_gate is null) throw new InvalidOperationException("Staged preview admission requires its original memory gate.");
        _externalWork.TryGetValue(owner.Reference, out var previous);
        workspace = Math.Max(workspace, previous);
        var total = checked(_preparedAllowance + workspace);
        foreach (var pair in _externalWork)
            if (pair.Key != owner.Reference) total = checked(total + pair.Value);
        var estimate = new ModelMemoryEstimate(Estimate.SourceBytes, total, Estimate.Evidence);
        // The outer preparation gate continues monitoring its reserve. This is an admission observation,
        // not a transferable reservation; already-live buffers make this repeated full estimate conservative.
        var run = _gate.RunAsync(estimate, _ => Task.FromResult(true), token).GetAwaiter().GetResult();
        if (run.Failure is { } failure)
        {
            AdmissionFailed = true;
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
        token.ThrowIfCancellationRequested();
        if (run.MemoryPressure || !run.Admitted || !run.Result)
        {
            AdmissionFailed = true;
            throw new PreviewMemoryPressureException();
        }
        _externalWork[owner.Reference] = workspace;
        Estimate = estimate;
    }

    /// <summary>Distinguishes capacity refusal from an optional idle's recoverable source-read failure.</summary>
    internal sealed class PreviewMemoryPressureException() : IOException(
        "The selected model appearance could not retain the existing memory admission reserve.")
    {
    }

    /// <summary>Only ordinary source or preparation failures may retire an automatic clip to rest.</summary>
    private static bool IsUnavailableIdle(Exception failure) => failure is IOException or InvalidDataException or
        UnauthorizedAccessException or NotSupportedException or ArgumentException;

    /// <summary>Requires every actual model or animation read to match an occurrence admitted by the complete plan.</summary>
    internal Gr2SourceFootprint Require(ModelSourceItem item)
    {
        if (!_sources.TryGetValue(item.Reference, out var source))
            throw new IOException("An unadmitted Granny companion was selected after memory admission.");
        source.ValidateIdentity(item);
        return source;
    }
}
