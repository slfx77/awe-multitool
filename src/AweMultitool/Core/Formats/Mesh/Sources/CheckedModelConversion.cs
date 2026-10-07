// SPDX-License-Identifier: 0BSD
using System.Globalization;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Captures checked original models for Shared conversion without consulting mutable preview controls.</summary>
internal static class CheckedModelConversion
{
    /// <summary>Snapshots exact occurrences, relative destinations and format-specific choices before a picker can yield.</summary>
    /// <param name="source">The caller-owned borrowed adapter, retained through all conversion and cleanup work.</param>
    /// <param name="physicalRoot">The original physical folder containing every checked model and companion.</param>
    /// <param name="selection">Immutable checked requests; overlapping identical occurrences are emitted once.</param>
    /// <param name="cancellationToken">Cancels metadata capture without opening model payloads.</param>
    /// <returns>Immutable Shared inputs; source ownership stays with the caller.</returns>
    /// <exception cref="ArgumentException">A path escapes the root, an occurrence is ambiguous or a request is inconsistent.</exception>
    internal static IReadOnlyList<ModelInputItem> Capture(CheckedModelConversionSource source, string physicalRoot,
        IReadOnlyList<ModelPreviewRequest> selection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(physicalRoot);
        ArgumentNullException.ThrowIfNull(selection);
        cancellationToken.ThrowIfCancellationRequested();
        var root = Path.GetFullPath(physicalRoot);
        var seen = new Dictionary<AssetReference, ModelPreviewRequest>(new AssetReferenceComparer(source.PathComparer));
        var inputs = new List<ModelInputItem>(selection.Count);
        foreach (var request in selection)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ArgumentNullException.ThrowIfNull(request);
            if (!Enum.IsDefined(request.Source)) throw new ArgumentException("The model reader is undefined.", nameof(selection));
            var path = Path.GetFullPath(request.Path);
            var relative = AssetPath.Normalize(Path.GetRelativePath(root, path));
            string? occurrence = null;
            string? output = null;
            IReadOnlyDictionary<string, string>? options = null;
            if (request.Source == ModelSource.Shape)
            {
                if (request.OmtDirectoryOrdinal is not { } ordinal || ordinal < 0)
                    throw new ArgumentException("Checked OMT conversion requires an exact original directory ordinal.", nameof(selection));
                occurrence = string.Create(CultureInfo.InvariantCulture, $"omt-shape:{ordinal}");
                output = Path.ChangeExtension(relative, string.Create(CultureInfo.InvariantCulture, $"shape-{ordinal}.omt"));
                options = new Dictionary<string, string>(StringComparer.Ordinal)
                    { [OmtModelSelection.OptionName] = ordinal.ToString(CultureInfo.InvariantCulture) };
            }
            else if (request.OmtDirectoryOrdinal is not null || request.ChunkId != -1)
                throw new ArgumentException("A loose model cannot carry OMT directory provenance.", nameof(selection));
            else if (request.Source is ModelSource.Granny1 or ModelSource.Granny2)
                options = GrannyConversionSelection.CapturePhysicalSelection(root, request.AnimateOwnAnimation, request.AnimationPath);

            var reference = new AssetReference(source.Id, relative, occurrence);
            if (seen.TryGetValue(reference, out var previous))
            {
                if (previous.Source != request.Source || previous.ChunkId != request.ChunkId ||
                    previous.AnimateOwnAnimation != request.AnimateOwnAnimation ||
                    !source.PathComparer.Equals(previous.AnimationPath, request.AnimationPath))
                    throw new ArgumentException("Aliases of a checked occurrence disagree about its source selection.", nameof(selection));
                continue;
            }
            seen.Add(reference, request);
            var file = new FileInfo(path);
            var item = new ModelSourceItem(source, new AssetEntry(reference, file.Exists ? file.Length : null, Provenance: path));
            var input = ModelInputItem.DirectoryFile(item, root, relative, explicitlyNamed: true).WithReaderOptions(options);
            if (output is not null) input = input.WithOutputRelativePath(output);
            if (occurrence is not null) source.RegisterShape(reference);
            inputs.Add(input);
        }
        cancellationToken.ThrowIfCancellationRequested();
        return Array.AsReadOnly(inputs.ToArray());
    }
}
