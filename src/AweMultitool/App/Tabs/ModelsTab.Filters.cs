using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool;

/// <summary>Connects source-format visibility to the shared model hierarchy without changing preview or export ownership.</summary>
public sealed partial class ModelsTab
{
    private readonly BrowserTypeFilterSelection _modelTypes = new();

    /// <summary>Counts the complete cached catalog, including collapsed OMT shapes, when source membership changes.</summary>
    /// <remarks>Container headings are context rather than models and are not counted twice. Shared retains decisions
    /// for surviving types; clearing the catalog retires them. Search, expansion and language changes do not recount sources.</remarks>
    private void RefreshModelTypes()
    {
        var counts = new Dictionary<ModelSource, long>();
        foreach (var source in EnumerateModelFilterSources())
            counts[source] = counts.GetValueOrDefault(source) + 1;
        var updating = _updatingModelProjection;
        _updatingModelProjection = true;
        try
        {
            _modelTypes.ReplaceOptions(counts.OrderBy(static pair => pair.Key).Select(static pair =>
                new BrowserTypeFilterOption(pair.Key.ToString(), $"Models.Filter.{pair.Key}", pair.Value)));
        }
        finally { _updatingModelProjection = updating; }
    }

    /// <summary>Reads format identities from discovered rows without opening files, creating tiles or expanding containers.</summary>
    /// <returns>One source kind for each loose model or original cached OMT shape occurrence.</returns>
    private IEnumerable<ModelSource> EnumerateModelFilterSources()
    {
        foreach (var row in _all)
        {
            if (row is ModelEntry model)
                yield return model.Source;
            else if (row is ContainerEntry container)
                foreach (var shape in container.CachedChildren)
                    yield return shape.Source;
        }
    }

    /// <summary>Uses the existing immutable reader identity for visibility; container headings share their OMT shapes' type.</summary>
    /// <param name="tile">The original model or container adapter, retained across both browser modes.</param>
    /// <returns>Whether this row's source type is visible, independently of preview focus and checked exports.</returns>
    private bool ModelKindVisible(ModelThumbnailTile tile) => _modelTypes.IsSelected(tile.Reference.Source.ToString());

    /// <summary>Applies checkbox changes through the existing shared hierarchy while preserving its logical selection.</summary>
    /// <param name="sender">The retained source-type selection controller.</param>
    /// <param name="args">The committed visibility or option-count notification.</param>
    private void OnModelTypesChanged(object? sender, EventArgs args)
    {
        if (_updatingModelProjection || !_constructed || _disposed) return;
        try { ApplyFilter(); }
        catch (Exception error) { Report(error, _catalogStatus); }
    }
}
