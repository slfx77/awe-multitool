// SPDX-License-Identifier: 0BSD
using System.Globalization;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Captures bounded content-recognized model inputs and exact nested OMT shapes before output planning.</summary>
internal sealed class ModelInputDiscovery
{
    private readonly IReadOnlyDictionary<string, string> _readerOptions;
    private readonly ModelSourceRegistry _readers = ModelWorkflow.CreateReaders();
    private readonly List<ModelInputItem> _inputs = [];
    private long _pathCharacters;
    private long _optionCharacters;
    private bool _complete;

    /// <summary>Retains a previously frozen Granny option bag for this one metadata discovery.</summary>
    internal ModelInputDiscovery(IReadOnlyDictionary<string, string> readerOptions) => _readerOptions = readerOptions;

    /// <summary>Copies bounded Granny-only options before discovery can yield to its caller.</summary>
    /// <exception cref="ArgumentException">An option is invalid, oversized or belongs to another format.</exception>
    internal static IReadOnlyDictionary<string, string> CaptureOptions(IReadOnlyDictionary<string, string>? readerOptions)
    {
        var result = ModelOptionBag.Copy(readerOptions);
        if (result.Keys.Any(static key => !GrannyModelSourceOptions.IsOption(key)))
            throw new ArgumentException("Batch conversion accepts only bounded Granny reader options.", nameof(readerOptions));
        return result;
    }

    /// <summary>Probes an original payload and captures only model candidates, expanding valid OMT directories.</summary>
    /// <param name="item">The original physical and logical mapping, with no writer output reserved yet.</param>
    /// <param name="source">The borrowed occurrence adapter used by the item and any discovered shape.</param>
    /// <param name="cancellationToken">Cancels probing, bounded staging and directory traversal.</param>
    /// <remarks>Individual read and strict-directory failures remain inputs for execution's per-item diagnostics.</remarks>
    internal async ValueTask CaptureAsync(ModelInputItem item, CheckedModelConversionSource source,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_complete, this);
        cancellationToken.ThrowIfCancellationRequested();
        var selected = await ProbeAsync(item.Source, cancellationToken).ConfigureAwait(false);
        if (selected?.Kind == ModelSourceSelectionKind.NotAModel) return;
        if (selected?.Reader?.FormatId == "awt.omt" &&
            await TryExpandShapesAsync(item, source, cancellationToken).ConfigureAwait(false)) return;
        if (selected is { Matches.Count: 1 } && selected.Matches[0].FormatId is "awt.grn" or "awt.gr2")
            item = item.WithReaderOptions(_readerOptions);
        Add(item);
    }

    /// <summary>Captures a shape already identified by a strict catalog, preserving its complete outer occurrence.</summary>
    /// <param name="item">The original complete-container input and safe output mapping.</param>
    /// <param name="source">The borrowed adapter on which the exact shape alias will be registered.</param>
    /// <param name="ordinal">The raw all-entry OMT directory ordinal, independent of chunk ID or name.</param>
    internal void AddShape(ModelInputItem item, CheckedModelConversionSource source, int ordinal)
    {
        var token = ordinal.ToString(CultureInfo.InvariantCulture);
        var original = item.Source.Reference;
        var occurrence = original.OccurrenceId is null ? "omt-shape:" + token : original.OccurrenceId + "/omt-shape:" + token;
        var reference = new AssetReference(source.Id, original.Path, occurrence);
        var shape = new ModelSourceItem(source, item.Source.Entry with { Reference = reference });
        var mapped = item.Origin switch
        {
            ModelInputOrigin.DirectoryFile => ModelInputItem.DirectoryFile(shape, item.InputDirectory!, item.RelativePath, item.ExplicitlyNamed),
            ModelInputOrigin.ContainerEntry => ModelInputItem.ContainerEntry(shape, item.PhysicalInputPath, item.RelativePath, item.ExplicitlyNamed),
            _ => ModelInputItem.File(shape, item.PhysicalInputPath)
        };
        var relative = item.OutputRelativePath ?? (item.Origin == ModelInputOrigin.ContainerEntry
            ? Path.GetFileNameWithoutExtension(item.PhysicalInputPath) + "/" + item.RelativePath : item.RelativePath);
        var extension = Path.GetExtension(relative);
        if (extension.Length == 0) extension = ".omt";
        mapped = mapped.WithReaderOptions(new Dictionary<string, string>(StringComparer.Ordinal) { [OmtModelSelection.OptionName] = token })
            .WithOutputRelativePath(Path.ChangeExtension(relative, "shape-" + token + extension));
        Add(mapped);
        source.RegisterShape(reference, original);
    }

    /// <summary>Publishes the completed immutable snapshot and closes further metadata admission.</summary>
    internal IReadOnlyList<ModelInputItem> Complete()
    {
        _complete = true;
        return _inputs.AsReadOnly();
    }

    /// <summary>Retains ordinary read failures without converting them into fabricated format evidence.</summary>
    private async ValueTask<ModelSourceSelection?> ProbeAsync(ModelSourceItem item, CancellationToken cancellationToken)
    {
        try
        {
            var candidate = await ModelSourceCandidate.CreateAsync(item, cancellationToken).ConfigureAwait(false);
            return _readers.Probe(candidate, cancellationToken);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }
    }

    /// <summary>Reads a strict directory using one bounded temporary file only when an archive cursor cannot seek.</summary>
    private async ValueTask<bool> TryExpandShapesAsync(ModelInputItem item, CheckedModelConversionSource source,
        CancellationToken cancellationToken)
    {
        OmtDirectory directory;
        try
        {
            await using var stream = await item.Source.OpenReadAsync(cancellationToken).ConfigureAwait(false);
            directory = OmtSourceAccess.Read(stream, item.Source.Length,
                input => OmtFile.ReadStrict(input, cancellationToken), cancellationToken);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return false;
        }
        var expanded = false;
        foreach (var entry in directory.SourceEntries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry.Type != OmtFile.ShapeType) continue;
            AddShape(item, source, entry.Ordinal);
            expanded = true;
        }
        return expanded;
    }

    /// <summary>Charges Shared's aggregate count and text budgets before retaining each immutable occurrence.</summary>
    /// <exception cref="ArgumentException">The complete input count, path text or option text budget is exceeded.</exception>
    private void Add(ModelInputItem item)
    {
        ObjectDisposedException.ThrowIf(_complete, this);
        if (_inputs.Count >= ModelOutputRequest.MaximumItems)
            throw new ArgumentException("The model input snapshot exceeds its item budget.");
        var paths = (long)item.PhysicalInputPath.Length + item.RelativePath.Length +
            (item.InputDirectory?.Length ?? 0) + (item.OutputRelativePath?.Length ?? 0);
        if (_pathCharacters + paths > ModelOutputRequest.MaximumPathCharacters)
            throw new ArgumentException("The model input snapshot exceeds its path-text budget.");
        long options = 0;
        foreach (var (key, value) in item.ReaderOptions) options += key.Length + (long)value.Length;
        if (_optionCharacters + options > ModelOutputRequest.MaximumReaderOptionCharacters)
            throw new ArgumentException("The model input snapshot exceeds its reader-option text budget.");
        _pathCharacters += paths;
        _optionCharacters += options;
        _inputs.Add(item);
    }
}
