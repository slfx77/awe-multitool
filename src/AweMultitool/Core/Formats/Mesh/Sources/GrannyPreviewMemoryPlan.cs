// SPDX-License-Identifier: 0BSD
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Retains exact original Granny preview bounds alongside an explained memory reservation.</summary>
internal sealed class GrannyPreviewMemoryPlan
{
    private readonly Dictionary<AssetReference, Gr2SourceFootprint> _sources;

    private GrannyPreviewMemoryPlan(Dictionary<AssetReference, Gr2SourceFootprint> sources, ModelMemoryEstimate estimate)
    {
        _sources = sources;
        Estimate = estimate;
    }

    /// <summary>The existing Shared admission estimate with its unchanged minimum and execution reserve.</summary>
    internal ModelMemoryEstimate Estimate { get; }

    /// <summary>Observes all selected original headers without decoding payloads or taking source ownership.</summary>
    /// <returns>A complete plan, or null when any original cannot provide bounded content-based evidence.</returns>
    internal static async Task<GrannyPreviewMemoryPlan?> TryCreateAsync(ModelReadContext context, CancellationToken token)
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
        }
        const long mib = 1024L * 1024;
        // Preserve the existing preview baseline. Its writer/image workspace covers base owned images here:
        // this admission never runs a file writer. Geometry and external decoded pixels have independent caps.
        var allowance = 2304 * mib + (own || animation is not null ? 512 * mib : 0) +
            (outfit is not null ? 1792 * mib : 0);
        var estimate = new ModelMemoryEstimate(originalWork, allowance,
            "Granny preview: 8x the sum of max(encoded bytes, declared expanded bytes) for each exact original occurrence. " +
            "The complete bounded headers and encoded extents are checked again before decompression. " +
            "Retains the 2304 MiB preview baseline (512 MiB geometry, 256 MiB encoded companions, 512 MiB owned-image workspace, " +
            "512 MiB section workspace and 512 MiB external decoded pixels). Selected animation adds its independent 512 MiB prepared budget; " +
            "an outfit adds 512 MiB geometry, 512 MiB owned images, 512 MiB external decoded pixels and 256 MiB encoded companions. " +
            "Shared minimum, execution reserve and pressure monitoring are unchanged; these are estimates, not process hard limits.");
        return new GrannyPreviewMemoryPlan(sources, estimate);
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
