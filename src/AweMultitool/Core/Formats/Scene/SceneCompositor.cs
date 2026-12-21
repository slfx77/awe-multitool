using AweMultitool.Core.Formats.Canvas;

namespace AweMultitool.Core.Formats.Scene;

/// <summary>
///     Draws a room the way the engine does: a backdrop, then each <c>2DOB</c> layer over it.
/// </summary>
/// <remarks>
///     <para>
///         A painter's algorithm, not a renderer. The whole of the difficulty is in the ordering and the
///         anchor, and both are measured rather than assumed.
///     </para>
///     <para>
///         <b>The anchor is the top-left corner, with Y running down.</b> Reading a body's X and Y that way
///         and checking it against its own room's dimensions places 510 of <i>Battle for Bikini Bottom</i>'s
///         522 resolvable bodies wholly inside the room, against 399 for a centre reading. The dozen that
///         fall outside are art that genuinely overhangs an edge — a road marking 23 pixels past the left,
///         and ten copies of a coin whose bottom row sits 12 pixels below a 1440-pixel floor.
///     </para>
///     <para>
///         <b>Record order is not draw order</b>, and neither is Y. The depth key at <c>2DOB</c>+46
///         decides, read descending — see <see cref="SceneBody.InDrawOrder(SceneDocument)" /> for the pair of
///         records that settles which way round that is. It matters in 20 of
///         <i>
///             Battle for Bikini
///             Bottom
///         </i>
///         's 115 rooms; in the other 95 no two layers overlap in an opaque pixel, so the order is
///         unobservable there and proves nothing either way.
///     </para>
/// </remarks>
public static class SceneCompositor
{
    /// <summary>
    ///     The largest room the compositor will allocate. The tallest real one is 640 by 4800.
    /// </summary>
    private const int MaxSide = 16384;

    /// <summary>Composites a scene.</summary>
    /// <param name="scene">The parsed scene.</param>
    /// <param name="art">The art store for that scene.</param>
    /// <param name="order">Which way to read the depth key.</param>
    /// <param name="cancellationToken">Cancels image composition and source-alpha capture.</param>
    public static SceneComposite Render(
        SceneDocument scene,
        SceneArtLibrary art,
        SceneDepthOrder order = SceneDepthOrder.LargestInFront,
        CancellationToken cancellationToken = default)
    {
        return Render(scene, art, new SceneCompositorOptions { DepthOrder = order }, cancellationToken);
    }

    /// <summary>Composites the selected parts of a scene.</summary>
    /// <param name="scene">The original parsed body occurrences.</param>
    /// <param name="art">The retained decoded art library.</param>
    /// <param name="options">Background, body inclusion and depth-order choices.</param>
    /// <param name="cancellationToken">Cancels composition and immutable source-alpha capture.</param>
    /// <remarks>
    ///     The room dimensions always come from the complete body set. Filtering changes what is drawn,
    ///     not the coordinate system it is drawn into; in particular, hiding generation 3's largest
    ///     layer must not resize the preview around whichever smaller layer remains.
    /// </remarks>
    public static SceneComposite Render(
        SceneDocument scene,
        SceneArtLibrary art,
        SceneCompositorOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(art);
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();

        var bodies = SceneBody.InDrawOrder(scene, options.DepthOrder);
        var background = art.Background;
        var canvas = Ground(background, bodies, art, cancellationToken);
        var coverage = new SceneRasterCoverageCache();
        var includedOffsets = options.IncludedBodyOffsets is null
            ? null
            : new HashSet<int>(options.IncludedBodyOffsets);

        if (options.IncludeBackground && background is not null)
        {
            Blit(canvas, background, 0, 0, cancellationToken);
        }

        var placements = new List<ScenePlacement>(bodies.Count);
        foreach (var body in bodies)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (includedOffsets is not null && !includedOffsets.Contains(body.Record.Offset))
            {
                continue;
            }

            var image = art.Resolve(body.Art);
            var x = (int)MathF.Round(body.X);
            var y = (int)MathF.Round(body.Y);

            if (image is not null)
            {
                Blit(canvas, image, x, y, cancellationToken);
            }

            var mask = image is null ? null : coverage.Capture(image, cancellationToken);

            placements.Add(new ScenePlacement
            {
                Body = body,
                X = x,
                Y = y,
                Width = image?.Width ?? 0,
                Height = image?.Height ?? 0,
                Resolved = image is not null,
                Coverage = mask,
                CoverageUnavailableReason = image is not null && mask is null ? SceneRasterCoverageCache.BudgetOmission : null
            });
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new SceneComposite
        {
            Image = canvas,
            Placements = placements,
            HasBackground = options.IncludeBackground && background is not null,
            HasUniquePrimaryBackground = art.HasUniquePrimaryBackground && background is not null,
            AlternateBackgroundCount = art.AlternateBackgroundCount
        };
    }

    /// <summary>
    ///     The surface to draw on: the room as the game presents it, so art that overhangs an edge is
    ///     clipped exactly as the game clips it.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Generation 2 states the size outright — the canvas named <c>background</c>, which is the
    ///         largest in the container in every one of the corpus's scenes.
    ///     </para>
    ///     <para>
    ///         Generation 3 has no such name, so the room is taken to be its largest layer. That is not the
    ///         union of every layer, which was the obvious first try and is wrong: a room like the Movie's
    ///         <c>rockmaze</c> places a light-glow sprite well outside the backdrop, and measuring the union
    ///         stretched an 800-pixel room to 946 and left the extra as blank margin.
    ///     </para>
    /// </remarks>
    /// <param name="background">The optional decoded generation-two backdrop.</param>
    /// <param name="bodies">All bodies, including those hidden by the current selection.</param>
    /// <param name="art">The retained source-art resolver.</param>
    /// <param name="cancellationToken">Cancels body traversal before allocating the target surface.</param>
    /// <returns>A transparent target with the canonical room dimensions.</returns>
    private static CanvasImage Ground(
        CanvasImage? background, IReadOnlyList<SceneBody> bodies, SceneArtLibrary art, CancellationToken cancellationToken)
    {
        if (background is not null)
        {
            return Blank(background.Width, background.Height);
        }

        var width = 1;
        var height = 1;
        var largest = 0L;

        foreach (var body in bodies)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (art.Resolve(body.Art) is not { } image)
            {
                continue;
            }

            var area = (long)image.Width * image.Height;
            if (area > largest)
            {
                largest = area;
                width = image.Width;
                height = image.Height;
            }
        }

        return Blank(Math.Min(width, MaxSide), Math.Min(height, MaxSide));
    }

    private static CanvasImage Blank(int width, int height)
    {
        return new CanvasImage(width, height, 32, new byte[width * height * 4]);
    }

    /// <summary>
    ///     Draws one image over another, source-over, clipped to the target.
    /// </summary>
    /// <remarks>
    ///     Straight alpha, not premultiplied, because that is what every decoder in this tool produces.
    ///     The two shortcuts matter on real data: a fully transparent pixel is the common case in a
    ///     colour-keyed cutout, and a fully opaque one is the whole of a backdrop, so neither should pay
    ///     for the blend.
    /// </remarks>
    /// <param name="target">The mutable room composition.</param>
    /// <param name="source">Borrowed straight-alpha pixels that remain unchanged.</param>
    /// <param name="left">Source top-left column in room pixels.</param>
    /// <param name="top">Source top-left row in room pixels.</param>
    /// <param name="cancellationToken">Cancels between rows and at most every 4096 pixel visits.</param>
    private static void Blit(CanvasImage target, CanvasImage source, int left, int top, CancellationToken cancellationToken)
    {
        var x0 = Math.Max(0, -left);
        var y0 = Math.Max(0, -top);
        var x1 = Math.Min(source.Width, target.Width - left);
        var y1 = Math.Min(source.Height, target.Height - top);

        for (var y = y0; y < y1; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sourceRow = y * source.Width * 4;
            var targetRow = ((top + y) * target.Width + left) * 4;

            for (var x = x0; x < x1; x++)
            {
                if ((x & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
                var s = sourceRow + x * 4;
                var alpha = source.Rgba[s + 3];
                if (alpha == 0)
                {
                    continue;
                }

                var t = targetRow + x * 4;
                if (alpha == 255)
                {
                    target.Rgba[t] = source.Rgba[s];
                    target.Rgba[t + 1] = source.Rgba[s + 1];
                    target.Rgba[t + 2] = source.Rgba[s + 2];
                    target.Rgba[t + 3] = 255;
                    continue;
                }

                Blend(target.Rgba, t, source.Rgba, s, alpha);
            }
        }
    }

    private static void Blend(byte[] target, int t, byte[] source, int s, byte alpha)
    {
        var inverse = 255 - alpha;
        var outAlpha = alpha + target[t + 3] * inverse / 255;

        for (var channel = 0; channel < 3; channel++)
        {
            var blended = source[s + channel] * alpha + target[t + channel] * target[t + 3] * inverse / 255;
            target[t + channel] = (byte)(outAlpha == 0 ? 0 : blended / outAlpha);
        }

        target[t + 3] = (byte)outAlpha;
    }
}
