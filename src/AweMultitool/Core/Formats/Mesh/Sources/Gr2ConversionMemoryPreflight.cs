// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Granny;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Bounds a loose Granny 2 animation selected for ordinary model conversion.</summary>
internal sealed class Gr2ConversionMemoryPreflight : IModelConversionMemoryPreflight
{
    internal const long ConservativeAnimationBytes = 8L * GrannyModelLoader.MaximumSourceBytes;
    private const long PreparedAnimationBytes = 512L * 1024 * 1024;
    internal static Gr2ConversionMemoryPreflight Instance { get; } = new();

    /// <inheritdoc />
    public bool Applies(ModelOutputItem item, IReadOnlyDictionary<string, string> readerOptions) =>
        item.Selection?.Reader is Gr2ModelSourceReader && item.Input.Source.Source is FolderAssetSource &&
        readerOptions.TryGetValue(GrannyModelSourceOptions.AnimationSourceOption, out var path) &&
        (path.Contains('/') || path.Contains('\\')) && !readerOptions.ContainsKey(GrannyModelSourceOptions.BfbbOutfitSourceOption);

    /// <inheritdoc />
    public async ValueTask<ModelMemoryEstimate> PrepareAsync(ModelReadContext context, ModelMemoryEstimate conservative,
        CancellationToken cancellationToken)
    {
        if (context.NativeDetail != ModelNativeDetail.Metadata || context.CacheScope is not AseModelReadCache cache ||
            conservative.CompanionBytes < ConservativeAnimationBytes)
            return conservative;

        var animationItem = GrannyModelSourceOptions.ResolveAnimation(context, cancellationToken);
        if (animationItem?.Source is not FolderAssetSource) return conservative;
        var model = await Gr2SourceFootprint.TryReadAsync(context.Item, cache, cancellationToken).ConfigureAwait(false);
        if (model is null) return conservative;
        var animation = await Gr2SourceFootprint.TryReadAsync(animationItem, cache, cancellationToken).ConfigureAwait(false);
        if (animation is null) return conservative;

        var codecScratch = Math.Max(model.DecoderWorkingBytes, animation.DecoderWorkingBytes);
        var working = checked(8L * Math.Max(animation.EncodedBytes, animation.ExpandedBytes) +
            animation.ExpandedBytes + codecScratch);
        var retained = conservative.CompanionBytes - ConservativeAnimationBytes;
        var estimate = new ModelMemoryEstimate(conservative.SourceBytes, retained + working + 2 * PreparedAnimationBytes,
            $"The selected Granny 2 animation has {animation.EncodedBytes} encoded and {animation.ExpandedBytes} expanded bytes. " +
            $"Conversion reserves {working} bytes for reading it (including {codecScratch} codec workspace), {PreparedAnimationBytes} for its parsed animation data, " +
            $"and {PreparedAnimationBytes} for preparing the scene animation. " +
            $"The other model and writer allowances total {retained} bytes in addition to the primary source and execution reserve.");
        if (estimate.RequiredAvailableBytes >= conservative.RequiredAvailableBytes) return conservative;
        cache.ConversionMemoryPlan = new SourcePlan(model, animation);
        return estimate;
    }

    /// <summary>The two original section tables retained for identity and size verification at the actual reads.</summary>
    internal sealed record SourcePlan(Gr2SourceFootprint Model, Gr2SourceFootprint Animation, bool BoundDecode = true)
    {
        /// <summary>Shares one allowance across parsing the external section data and preparing its clip graph.</summary>
        internal (Gr2TypeTree Tree, IReadOnlyList<Gr2AnimationClip> Clips) ReadAnimation(byte[] bytes, string path,
            CancellationToken token)
        {
            var budget = BoundDecode ? new Gr2AnimationReadBudget(PreparedAnimationBytes, token) : null;
            var tree = GrannyModelSourceRead.ParseGr2(bytes, path, token, Animation.ExpandedBytes, budget);
            return (tree, Gr2AnimationReader.Read(tree, budget));
        }

        internal void PrepareRetry(ModelReadContext context)
        {
            Model.ValidateIdentity(context.Item);
            var cache = (AseModelReadCache)context.CacheScope;
            cache.ConversionMemoryPlan = this with { BoundDecode = false };
        }
    }
}
