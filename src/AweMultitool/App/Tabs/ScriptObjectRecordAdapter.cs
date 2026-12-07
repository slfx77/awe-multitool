using AweMultitool.Core.Presentation.Scripts;
using AweMultitool.Records;
using Microsoft.UI.Xaml;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Inspection;
using Slfx77.Multitool.Core.Localization;
using Slfx77.Multitool.WinUI.Documents;
using Slfx77.Multitool.WinUI.Localization;

namespace AweMultitool;

/// <summary>Shows a selected script object as a record in place of the shared details view, and routes its links.</summary>
/// <remarks>
///     Use on the window's UI thread. The adapter owns neither control: it fills the record view from the same
///     document the presenter builds for the shared view, decides which of the two views the details panel shows,
///     and hands an invoked link's target to the tab's existing reference navigation. Every other selection
///     keeps the shared details view.
/// </remarks>
internal sealed class ScriptObjectRecordAdapter : IDisposable
{
    /// <summary>The catalog key of the final row under a list longer than the record view draws.</summary>
    private const string MoreRowsKey = "Scripts.Details.MoreRows";

    private readonly StructuredDetailsView _details;
    private readonly Action<InspectionTarget> _navigate;
    private readonly RecordView _record;
    private bool _detailsPanelSelected = true;
    private bool _disposed;
    private StructuredDocument? _document;
    private LocalizationController? _localization;
    private CancellationToken _sourceCancellation;

    /// <summary>Connects the record view's links to the tab's reference navigation.</summary>
    /// <param name="record">The record view, collapsed until an object is shown.</param>
    /// <param name="details">The shared details view that shows every other selection.</param>
    /// <param name="navigate">The tab's existing navigation for an activated reference.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    internal ScriptObjectRecordAdapter(RecordView record, StructuredDetailsView details,
        Action<InspectionTarget> navigate)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(navigate);
        _record = record;
        _details = details;
        _navigate = navigate;
        _record.LinkInvoked += OnLinkInvoked;
    }

    /// <summary>Adopts the window's display language and follows its changes.</summary>
    /// <param name="localization">The owning window's localization.</param>
    /// <exception cref="ArgumentNullException">The localization is null.</exception>
    internal void Bind(LocalizationController localization)
    {
        ArgumentNullException.ThrowIfNull(localization);
        if (_disposed || ReferenceEquals(_localization, localization))
        {
            return;
        }

        if (_localization is { } previous)
        {
            previous.Language.Changed -= OnLanguageChanged;
        }

        _localization = localization;
        localization.Language.Changed += OnLanguageChanged;
        if (_document is { } document)
        {
            Render(document, localization.Language.Catalog);
        }
    }

    /// <summary>Shows one object's details as a record and hides the shared details view behind it.</summary>
    /// <param name="document">The object's details from the current source.</param>
    /// <param name="sourceCancellation">The source's lifetime; a link is ignored once it is cancelled.</param>
    /// <returns>
    ///     False when the record cannot be shown: the adapter is retired, has no display language yet, or the
    ///     source is already cancelled. The caller then keeps the shared details view.
    /// </returns>
    /// <exception cref="ArgumentNullException">The document is null.</exception>
    internal bool TryShow(StructuredDocument document, CancellationToken sourceCancellation)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (_disposed || _localization is not { } localization || sourceCancellation.IsCancellationRequested)
        {
            return false;
        }

        // Rendered before it is adopted: a document that cannot be laid out leaves the shared view in place.
        Render(document, localization.Language.Catalog);
        _document = document;
        _sourceCancellation = sourceCancellation;
        ApplyVisibility();
        return true;
    }

    /// <summary>Removes the record and returns the details panel to the shared details view.</summary>
    internal void Clear()
    {
        _document = null;
        _sourceCancellation = default;
        _record.Show(null);
        if (!_disposed)
        {
            ApplyVisibility();
        }
    }

    /// <summary>Follows the inspector's panel selector: both views hide while another panel is selected.</summary>
    /// <param name="selected">Whether the details panel is the selected inspector panel.</param>
    internal void SetDetailsPanelSelected(bool selected)
    {
        _detailsPanelSelected = selected;
        if (!_disposed)
        {
            ApplyVisibility();
        }
    }

    /// <summary>Stops following the display language and the record's links, and empties the record.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _record.LinkInvoked -= OnLinkInvoked;
        if (_localization is { } localization)
        {
            localization.Language.Changed -= OnLanguageChanged;
        }

        _localization = null;
        _document = null;
        _sourceCancellation = default;
        _record.Show(null);
    }

    /// <summary>Turns the presenter's rows into the record view's plain model.</summary>
    /// <param name="layout">The object's sections as display text and navigation targets.</param>
    /// <returns>The record to draw. A row with a target becomes a link carrying that exact target.</returns>
    private static RecordDocument CreateRecord(ScriptObjectRecordLayout layout)
    {
        var sections = new RecordSection[layout.Sections.Count];
        for (var sectionIndex = 0; sectionIndex < sections.Length; sectionIndex++)
        {
            var section = layout.Sections[sectionIndex];
            var fields = new RecordField[section.Rows.Count];
            for (var rowIndex = 0; rowIndex < fields.Length; rowIndex++)
            {
                var row = section.Rows[rowIndex];
                fields[rowIndex] = new RecordField(row.Name, row.Value) { LinkTarget = row.Target };
            }

            sections[sectionIndex] = new RecordSection(section.Title, fields) { Count = section.Count };
        }

        return new RecordDocument(layout.Title, layout.Caption, sections);
    }

    /// <summary>Lays one document out in one display language and draws it.</summary>
    /// <param name="document">The object's details.</param>
    /// <param name="catalog">The display catalog for one coherent pass.</param>
    private void Render(StructuredDocument document, IStringCatalog catalog)
    {
        var record = CreateRecord(ScriptObjectRecordLayout.Create(document, catalog));
        _record.MoreRowsFormat = catalog.GetString(MoreRowsKey);
        _record.SetNumberCulture(catalog.Culture);
        _record.Show(record);
    }

    /// <summary>Shows the record while an object is on show, the shared view otherwise, and neither behind another panel.</summary>
    private void ApplyVisibility()
    {
        var showRecord = _detailsPanelSelected && _document is not null;
        _record.Visibility = showRecord ? Visibility.Visible : Visibility.Collapsed;
        _details.Visibility = _detailsPanelSelected && !showRecord ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Draws the record on show again in the new display language.</summary>
    /// <param name="sender">The window's display language.</param>
    /// <param name="args">The change notification.</param>
    private void OnLanguageChanged(object? sender, EventArgs args)
    {
        if (!_disposed && _document is { } document && _localization is { } localization)
        {
            Render(document, localization.Language.Catalog);
        }
    }

    /// <summary>Checks the record, its visibility and the source lifetime before invoking the tab's navigation.</summary>
    /// <param name="sender">The record view.</param>
    /// <param name="args">The invoked field's target.</param>
    /// <remarks>
    ///     The same conditions the shared details view applies to its own links: a link of a retired or hidden
    ///     record, or a target from another source binding, does nothing.
    /// </remarks>
    private void OnLinkInvoked(object? sender, RecordLinkInvokedEventArgs args)
    {
        if (_disposed || _document is not { } document || !_record.IsLoaded ||
            _record.Visibility != Visibility.Visible || _sourceCancellation.IsCancellationRequested ||
            args.LinkTarget is not InspectionTarget target || !ReferenceEquals(target.Domain, document.Domain))
        {
            return;
        }

        _navigate(target);
    }
}
