// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Collections.ObjectModel;
using System.Text;
using AweMultitool.Core.Formats.Mesh.Ase;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Sources;
using Slfx77.Multitool.Media.IO;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Applies AWE's existing sibling topology, class and prefix donor rules within an already-retained source.</summary>
/// <remarks>Only a suggestion is produced. The original scene, positions, face order, UVs and normals are never
/// overwritten. Rendering may explicitly prepare a derived surface after retaining original source semantics.</remarks>
public static class AseModelDonorResolver
{
    /// <summary>Bounds the sibling catalog before opening any donor payload.</summary>
    public const int MaximumCandidates = 256;
    /// <summary>Bounds total decoded ASE bytes examined during one search, independently of retained image caches.</summary>
    public const int MaximumScannedBytes = 128 * 1024 * 1024;

    /// <summary>Returns an exact donor suggestion without taking ownership of the caller's source, stream or scene.</summary>
    /// <param name="original">The strictly parsed original scene, retained unchanged.</param>
    /// <param name="context">The existing retained source and companion policy; no new source is opened.</param>
    /// <param name="cancellationToken">Cancels enumeration, candidate reads and area comparisons.</param>
    /// <returns>A resolved, missing, ambiguous, unsupported or unnecessary suggestion with explicit provenance.</returns>
    /// <exception cref="InvalidDataException">An admitted donor is malformed during conversion or inspection.</exception>
    /// <exception cref="NotSupportedException">An admitted donor revision, encoding or read budget is unsupported.</exception>
    public static async ValueTask<AseModelDonorResolution> ResolveAsync(AseScene original, ModelReadContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        var originalReference = context.Item.Reference;
        if (HasSurface(original) || !original.Objects.Any(static obj => obj.Frames.Count > 0))
            return new(AseModelDonorStatus.NotRequired, original, originalReference,
                "The original already has a surface or has no mesh snapshots; existing donor policy does not search.");
        var wanted = Signature(original);
        if (wanted.Any(static pair => pair.Faces == 0))
            return new(AseModelDonorStatus.Unsupported, original, originalReference,
                "The original contains a zero-face snapshot. Existing donor policy requires exact vertex and face counts; vertex-count-only reconstruction is not supported.");

        var directory = DirectoryOf(originalReference.Path);
        var siblings = new List<AssetEntry>();
        await foreach (var entry in context.Item.Source.EnumerateAsync(
            directory.Length == 0 ? null : directory, cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!context.Item.Source.PathComparer.Equals(DirectoryOf(entry.Reference.Path), directory) ||
                !Path.GetExtension(entry.Reference.Path).Equals(".ase", StringComparison.OrdinalIgnoreCase)) continue;
            if (siblings.Count == MaximumCandidates)
                return new(AseModelDonorStatus.Unsupported, original, originalReference,
                    "ASE donor search exceeds its 256-sibling limit.");
            siblings.Add(entry);
        }
        var collision = siblings.GroupBy(static entry => Path.GetFileName(entry.Reference.Path), StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(static group => group.Skip(1).Any());
        if (collision is not null)
            return new(AseModelDonorStatus.Ambiguous, original, originalReference,
                "Case-insensitive sibling names identify more than one source occurrence; the existing game's donor lookup cannot distinguish them.",
                candidates: collision.Select(static entry => entry.Reference));

        var candidates = new List<AssetReference>();
        var malformedPreviewDonors = new List<AssetReference>();
        AseDonorCandidate? selected = null;
        var sourceClass = AseClassTable.Default.ClassFor(originalReference.Path);
        var sourceName = Path.GetFileNameWithoutExtension(originalReference.Path);
        var scannedBytes = 0;
        foreach (var reference in siblings.Select(static entry => entry.Reference)
            .OrderBy(static reference => reference.Path, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (reference == originalReference) continue;
            var matches = await context.CompanionResolver(context.Item, Path.GetFileName(reference.Path),
                cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (matches.Count > 1)
                return new(AseModelDonorStatus.Ambiguous, original, originalReference,
                    "The retained-source companion policy returned several occurrences for an admitted sibling name.",
                    candidates: matches.Select(static match => match.Reference));
            if (matches.Count == 0)
                return new(AseModelDonorStatus.Missing, original, originalReference,
                    "An enumerated donor sibling is no longer resolvable by the retained-source companion policy.",
                    candidates: [reference]);
            var item = matches[0];
            if (!ReferenceEquals(item.Source, context.Item.Source) || item.Reference != reference)
                return new(AseModelDonorStatus.Ambiguous, original, originalReference,
                    "The companion policy returned a different source occurrence than the admitted sibling; no path fallback was used.",
                    candidates: [reference, item.Reference]);

            SourceTextReadResult sourceText;
            await using (var input = await item.OpenReadAsync(cancellationToken).ConfigureAwait(false))
                sourceText = ReadText(input,
                    Math.Min(AseModelSourceReader.MaximumSourceBytes, MaximumScannedBytes - scannedBytes), cancellationToken);
            scannedBytes = checked(scannedBytes + sourceText.ByteCount);
            var text = sourceText.Text.StartsWith('\uFEFF') ? sourceText.Text[1..] : sourceText.Text;
            AseScene parsed;
            try
            {
                parsed = AseParser.ParseStrict(text, Path.GetFileNameWithoutExtension(item.Reference.Path),
                    item.Reference.Path, cancellationToken);
            }
            catch (InvalidDataException) when (context.Purpose == ModelReadPurpose.Preview)
            {
                malformedPreviewDonors.Add(item.Reference);
                continue;
            }
            if (!HasSurface(parsed) || !wanted.SequenceEqual(Signature(parsed))) continue;
            candidates.Add(item.Reference);
            var matchesClass = sourceClass is not null && string.Equals(
                AseClassTable.Default.ClassFor(item.Reference.Path), sourceClass, StringComparison.Ordinal);
            var prefixLength = CommonPrefix(Path.GetFileNameWithoutExtension(item.Reference.Path), sourceName);
            if (selected is null || RanksBefore(item.Reference, matchesClass, prefixLength, selected))
            {
                var provenance = new SceneSourceProvenance(item.Reference.Path, sourceText.Sha256);
                selected = new(item.Reference, parsed, provenance, matchesClass, prefixLength);
            }
        }
        if (selected is null)
            return new(AseModelDonorStatus.Missing, original, originalReference,
                "No textured ASE sibling has the same ordered mesh-object vertex and face counts.",
                malformedPreviewDonors: malformedPreviewDonors);

        return new(AseModelDonorStatus.Resolved, original, originalReference,
            "Selected by the existing ordered topology signature, exact engine-class preference, longest basename prefix and case-insensitive filename tie-break. This is a derived surface suggestion, not rewritten authored geometry.",
            selected.Scene, selected.Reference, selected.Provenance, PairObjects(original, selected.Scene, cancellationToken),
            candidates, malformedPreviewDonors);
    }

    /// <summary>Compares existing ranking keys without retaining another candidate's parsed geometry.</summary>
    private static bool RanksBefore(AssetReference reference, bool matchesClass, int prefixLength,
        AseDonorCandidate current)
    {
        if (matchesClass != current.MatchesClass) return matchesClass;
        if (prefixLength != current.SharedPrefixLength) return prefixLength > current.SharedPrefixLength;
        return StringComparer.OrdinalIgnoreCase.Compare(reference.Path, current.Reference.Path) < 0;
    }

    /// <summary>Recognizes the existing scene-level surface rule without manufacturing UVs or inspecting image pixels.</summary>
    private static bool HasSurface(AseScene scene) => scene.Objects.Any(static obj =>
        obj.Frames.Count > 0 && obj.Frames[0].TexCoords.Length > 0);

    /// <summary>Retains ordered counts for every mesh-bearing object, including rig names and coincident geometry.</summary>
    private static (int Vertices, int Faces)[] Signature(AseScene scene) => scene.Objects
        .Where(static obj => obj.Frames.Count > 0)
        .Select(static obj => (obj.Frames[0].Vertices.Length, obj.Frames[0].Faces.Length)).ToArray();

    /// <summary>Pairs source mesh ordinals and evaluates donor triangles against original rest positions.</summary>
    private static ReadOnlyCollection<AseModelDonorObjectMapping> PairObjects(AseScene original, AseScene donor,
        CancellationToken cancellationToken)
    {
        var originals = original.Objects.Select(static (obj, index) => (Object: obj, Index: index))
            .Where(static pair => pair.Object.Frames.Count > 0).ToArray();
        var donors = donor.Objects.Select(static (obj, index) => (Object: obj, Index: index))
            .Where(static pair => pair.Object.Frames.Count > 0).ToArray();
        var pairs = new List<AseModelDonorObjectMapping>();
        for (var index = 0; index < originals.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var own = originals[index].Object.Frames[0];
            var surface = donors[index].Object.Frames[0];
            var canBorrow = surface.TexCoords.Length > 0 && surface.TexFaces.Length == surface.Faces.Length;
            var ownArea = Area(own.Vertices, own.Faces, cancellationToken);
            var borrowedArea = Area(own.Vertices, surface.Faces, cancellationToken);
            var ratio = ownArea > 0 && borrowedArea > 0 ? borrowedArea / ownArea : null;
            var adopt = canBorrow && ratio is > .98f and < 1.02f;
            var reason = adopt
                ? "Existing float-area ratio admits donor topology for an explicitly derived preview; original faces and normals remain separate."
                : "Existing area rule rejects donor topology. Original face order must remain; no exact reconstructed appearance is claimed.";
            if (!canBorrow) reason = "The paired donor object has no complete surface domain.";
            pairs.Add(new(originals[index].Index, donors[index].Index, canBorrow, adopt, ownArea, borrowedArea,
                reason));
        }
        return pairs.AsReadOnly();
    }

    /// <summary>Matches the existing single-precision triangle-area calculation, retaining nonfinite results as unknown.</summary>
    private static float? Area(Vector3[] points, AseFace[] faces, CancellationToken cancellationToken)
    {
        var total = 0f;
        foreach (var face in faces)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if ((uint)face.A >= (uint)points.Length || (uint)face.B >= (uint)points.Length || (uint)face.C >= (uint)points.Length)
                return 0;
            var origin = points[face.A];
            total += Vector3.Cross(points[face.B] - origin, points[face.C] - origin).Length();
        }
        var area = total * .5f;
        return float.IsFinite(area) ? area : null;
    }

    /// <summary>Computes the existing case-insensitive basename ranking without assuming a minimum matching prefix.</summary>
    private static int CommonPrefix(string left, string right)
    {
        var count = 0;
        while (count < left.Length && count < right.Length && char.ToLowerInvariant(left[count]) == char.ToLowerInvariant(right[count]))
            count++;
        return count;
    }

    /// <summary>Returns the source-relative parent path without consulting the filesystem.</summary>
    private static string DirectoryOf(string path)
    {
        var separator = path.LastIndexOf('/');
        return separator < 0 ? string.Empty : path[..separator];
    }

    /// <summary>Streams admitted UTF-8 text and its original-byte digest without guessing another encoding.</summary>
    /// <param name="input">Borrowed donor input, left open for its caller to retire.</param>
    /// <param name="maximumBytes">Remaining encoded-source budget for this donor.</param>
    /// <param name="cancellationToken">Cancels bounded reads and publication.</param>
    /// <returns>Decoded text, byte count and same-read provenance.</returns>
    /// <exception cref="NotSupportedException">The admitted donor encoding or extent is unsupported.</exception>
    private static SourceTextReadResult ReadText(Stream input, int maximumBytes, CancellationToken cancellationToken)
    {
        try { return SourceFileRead.ReadToEndUtf8(input, maximumBytes, cancellationToken); }
        catch (DecoderFallbackException exception)
        { throw new NotSupportedException("ASE donor encoding requires ASCII or valid UTF-8.", exception); }
    }
}
