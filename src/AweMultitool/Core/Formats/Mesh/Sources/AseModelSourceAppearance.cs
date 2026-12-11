using System.Text;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Ase;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Sources;
using Slfx77.Multitool.Media.IO;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Prepares the established Models appearance from one retained ASE occurrence and its source-bound companions.</summary>
internal static class AseModelSourceAppearance
{
    /// <summary>Reads a bounded source, resolves its surface donor and prepares owned native geometry and textures.</summary>
    /// <param name="item">The exact occurrence in the caller-retained source; no ownership transfers.</param>
    /// <param name="cancellationToken">Cancels primary, donor, texture and appearance work before publication.</param>
    /// <returns>A prepared presentation with source and donor provenance, independent of every retired input stream.</returns>
    /// <exception cref="InvalidDataException">The source is malformed or a companion occurrence is ambiguous.</exception>
    /// <exception cref="NotSupportedException">Encoding, donor admission or bounded preparation exceeds supported limits.</exception>
    /// <exception cref="OperationCanceledException">The request was canceled.</exception>
    internal static async ValueTask<ModelDocument> PrepareAsync(ModelSourceItem item,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        cancellationToken.ThrowIfCancellationRequested();
        await using var input = await item.OpenReadAsync(cancellationToken).ConfigureAwait(false);
        await using var cache = new AseModelReadCache();
        var context = new ModelReadContext(item, input, cache, purpose: ModelReadPurpose.Preview);
        SourceTextReadResult sourceText;
        try { sourceText = SourceFileRead.ReadToEndUtf8(input, AseModelSourceReader.MaximumSourceBytes, cancellationToken); }
        catch (DecoderFallbackException failure)
        { throw new NotSupportedException("ASE preview requires ASCII or valid UTF-8 source text.", failure); }
        var text = sourceText.Text;
        if (text.StartsWith('\uFEFF')) text = text[1..];
        var scene = AseParser.ParseStrict(text, Path.GetFileNameWithoutExtension(item.Reference.Path),
            item.Reference.Path, cancellationToken);
        var donor = await AseModelDonorResolver.ResolveAsync(scene, context, cancellationToken).ConfigureAwait(false);
        if (donor.Status == AseModelDonorStatus.Ambiguous)
            throw new InvalidDataException($"ASE donor selection is ambiguous: {donor.Reason}");
        if (donor.Status == AseModelDonorStatus.Unsupported)
            throw new NotSupportedException(donor.Reason);
        var textures = new AseModelSourceTextures(item, cancellationToken);
        var appearance = AseModelAppearanceBuilder.Build(scene, textures, donor.DonorScene, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var diagnostics = appearance.Diagnostics.Concat(textures.Diagnostics).ToList();
        if (donor.Status == AseModelDonorStatus.Missing)
            diagnostics.Add(new SceneDiagnostic("awt.ase.donor-surface", DocumentText.Raw(donor.Reason)));
        foreach (var reference in donor.MalformedPreviewDonors)
        {
            diagnostics.Add(new SceneDiagnostic("awt.ase.invalid-preview-donor",
                DocumentText.Raw($"Skipped malformed ASE surface donor ‘{reference.Path}’.")));
        }
        var native = appearance.NativeStates.Concat(textures.NativeStates).ToList();
        native.Add(new SceneNativeState(new(SceneElementKind.Document), "awt.ase.preview-donor", 1,
            new JsonObject
            {
                ["status"] = donor.Status.ToString(),
                ["reason"] = donor.Reason,
                ["sourceId"] = donor.DonorReference?.SourceId,
                ["path"] = donor.DonorReference?.Path,
                ["occurrence"] = donor.DonorReference?.OccurrenceId,
                ["sha256"] = donor.DonorProvenance?.Sha256,
                ["policy"] = "Prepared Models appearance; original source conversion remains separate."
            }.ToJsonString()));
        return new ModelDocument(appearance.SourceFormat, appearance.Name, appearance.Scenes, appearance.Nodes,
            appearance.Meshes, appearance.Materials, appearance.Images, appearance.Samplers, appearance.Animations,
            appearance.DefaultSceneIndex, sourceIdentity: item.Reference.ToString(), extrasJson: appearance.ExtrasJson,
            skins: appearance.Skins, diagnostics: diagnostics, units: appearance.Units, sourceBasis: appearance.SourceBasis,
            nativeStates: native, layerSets: appearance.LayerSets, palettes: appearance.Palettes, cameras: appearance.Cameras)
        {
            SourceProvenance = new SceneSourceProvenance(item.Reference.Path, sourceText.Sha256),
            ReflectedFaces = appearance.ReflectedFaces
        };
    }
}
