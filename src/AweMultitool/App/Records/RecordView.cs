// SPDX-License-Identifier: 0BSD

using System.Globalization;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI.Text;

namespace AweMultitool.Records;

/// <summary>Draws one record as a title, a caption and sections of named values in a single aligned grid.</summary>
/// <remarks>
///     <para>
///         Use on the window's UI thread. The view is built in code and knows only <see cref="RecordDocument" />:
///         the host builds that plain model from its own data and handles <see cref="LinkInvoked" /> itself.
///     </para>
///     <para>
///         Every section starts with a heading band. Its rows share three columns (a glyph gutter, the names, the
///         values), so all values of a record start on one line. Every second visible row of a section is shaded,
///         and the shading is assigned again whenever a row opens or closes. A row with children shows a chevron
///         and is operated by one button spanning the row; its children are built on first expansion.
///     </para>
/// </remarks>
public sealed class RecordView : UserControl
{
    /// <summary>The glyph gutter: the chevron's 14 plus its left margin of 4.</summary>
    private const double GutterWidth = 18;

    /// <summary>How far each level of child rows moves right of its parent's names.</summary>
    private const double ChildIndent = 18;

    /// <summary>The tallest a code block grows before it scrolls.</summary>
    private const double CodeBlockMaxHeight = 400;

    private readonly SolidColorBrush _bandBrush = new() { Opacity = RecordRowBanding.RowBandOpacity };
    private readonly Style? _bodyStrongStyle;
    private readonly Style? _bodyStyle;
    private readonly Style? _captionStyle;
    private readonly SolidColorBrush _headerBrush = new() { Opacity = RecordRowBanding.SectionHeaderOpacity };
    private readonly StackPanel _layout = new() { Padding = new Thickness(12, 8, 12, 12) };
    private readonly ScrollViewer _scroll;
    private readonly SolidColorBrush _secondaryBrush = new();
    private readonly Style? _subtitleStyle;
    private readonly SolidColorBrush _transparentBrush = new(Colors.Transparent);
    private RecordDocument? _document;
    private string _moreRowsFormat = RecordChildCap.DefaultMoreRowsFormat;
    private CultureInfo _numberCulture = CultureInfo.CurrentCulture;

    /// <summary>Creates an empty view with the platform's text styles and the current theme's band colors.</summary>
    public RecordView()
    {
        _subtitleStyle = FindStyle("SubtitleTextBlockStyle");
        _bodyStrongStyle = FindStyle("BodyStrongTextBlockStyle");
        _bodyStyle = FindStyle("BodyTextBlockStyle");
        _captionStyle = FindStyle("CaptionTextBlockStyle");
        _scroll = new ScrollViewer
        {
            Content = _layout,
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollMode = ScrollMode.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        Content = _scroll;
        RefreshThemeBrushes();
        ActualThemeChanged += OnActualThemeChanged;
        Loaded += OnLoaded;
    }

    /// <summary>Raised when a person invokes a field's link, by pointer, keyboard or assistive technology.</summary>
    /// <remarks>The view does not navigate. The host receives the field's own target object and decides.</remarks>
    public event EventHandler<RecordLinkInvokedEventArgs>? LinkInvoked;

    /// <summary>
    ///     Gets or sets the text of the final row under a list longer than 1,000 rows, as a composite format:
    ///     {0} is the number of rows not drawn and {1} the number drawn.
    /// </summary>
    /// <remarks>
    ///     The host supplies this in the display language. It applies to rows built after it is set, so set it
    ///     before <see cref="Show" />. Null or blank text restores the built-in English text.
    /// </remarks>
    public string MoreRowsFormat
    {
        get => _moreRowsFormat;
        set => _moreRowsFormat = value ?? RecordChildCap.DefaultMoreRowsFormat;
    }

    /// <summary>Gets the title of the record on show, the view's accessible name when the host gives none.</summary>
    internal string? DocumentTitle => _document?.Title;

    /// <summary>Sets the culture that formats section counts and the final row of a capped list.</summary>
    /// <param name="culture">The display language's culture. It applies to rows built after the call.</param>
    /// <exception cref="ArgumentNullException">The culture is null.</exception>
    public void SetNumberCulture(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        _numberCulture = culture;
    }

    /// <summary>Replaces everything on show with one record, or clears the view.</summary>
    /// <param name="document">The record to draw, or null to show nothing.</param>
    /// <remarks>The view returns to its top. Rows that were expanded by hand start again from their defaults.</remarks>
    public void Show(RecordDocument? document)
    {
        _document = document;
        _layout.Children.Clear();
        if (document is null)
        {
            return;
        }

        RefreshThemeBrushes();
        var title = new TextBlock
        {
            Text = document.Title,
            Style = _subtitleStyle,
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true
        };
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level2);
        _layout.Children.Add(title);
        if (!string.IsNullOrEmpty(document.Caption))
        {
            _layout.Children.Add(new TextBlock
            {
                Text = document.Caption,
                Style = _captionStyle,
                Foreground = _secondaryBrush,
                Margin = new Thickness(0, 2, 0, 0),
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true
            });
        }

        var grid = CreateRowGrid(GutterWidth);
        grid.Margin = new Thickness(0, 8, 0, 0);
        foreach (var section in document.Sections)
        {
            AddSectionHeading(grid, section);
            var bands = new RecordSectionBands();
            AddRows(grid, section.Fields, 0, bands.Rows, bands);
            bands.Apply(_bandBrush);
        }

        _layout.Children.Add(grid);
        _scroll.ChangeView(null, 0, null, true);
    }

    /// <summary>Exposes the view as a named group that contains its headings, texts, links and expanders.</summary>
    /// <returns>The view's peer.</returns>
    protected override AutomationPeer OnCreateAutomationPeer()
    {
        return new RecordViewAutomationPeer(this);
    }

    /// <summary>Finds one of the platform's text styles in the application's resources.</summary>
    /// <param name="key">The style's resource key.</param>
    /// <returns>The style, or null when the application does not provide it; the text then keeps its defaults.</returns>
    private static Style? FindStyle(string key)
    {
        return Application.Current.Resources.TryGetValue(key, out var value) && value is Style style ? style : null;
    }

    /// <summary>Creates the three columns every row grid shares: the gutter, the names and the values.</summary>
    /// <param name="gutterWidth">The first column's width: the glyph gutter, plus the indent of child rows.</param>
    /// <returns>An empty grid; rows are added one by one.</returns>
    private static Grid CreateRowGrid(double gutterWidth)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gutterWidth) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        return grid;
    }

    /// <summary>Appends one automatically sized row to a grid.</summary>
    /// <param name="grid">The grid that grows.</param>
    /// <returns>The new row's index.</returns>
    private static int AddRow(Grid grid)
    {
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        return grid.RowDefinitions.Count - 1;
    }

    /// <summary>Puts an element into a grid cell; later elements of a cell are drawn above earlier ones.</summary>
    /// <param name="grid">The receiving grid.</param>
    /// <param name="element">The element to add.</param>
    /// <param name="row">The row's index.</param>
    /// <param name="column">The first column.</param>
    /// <param name="columnSpan">The number of columns covered.</param>
    private static void Place(Grid grid, FrameworkElement element, int row, int column, int columnSpan)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        Grid.SetColumnSpan(element, columnSpan);
        grid.Children.Add(element);
    }

    /// <summary>Adds the border behind one row and registers the row in its section's banding.</summary>
    /// <param name="grid">The grid holding the row.</param>
    /// <param name="row">The row's index.</param>
    /// <param name="node">The row's place in the banding.</param>
    /// <param name="siblings">The rows of the same list, in display order.</param>
    /// <param name="bands">The section's bands.</param>
    private static void AddBand(Grid grid, int row, RecordBandNode node, List<RecordBandNode> siblings,
        RecordSectionBands bands)
    {
        var band = new Border();
        Place(grid, band, row, 0, 3);
        siblings.Add(node);
        bands.Add(node, band);
    }

    /// <summary>Gives the text padding above and below a row's line: roomier for a section's own rows.</summary>
    /// <param name="depth">0 for a section's own rows, 1 and up for child rows.</param>
    /// <returns>The top and bottom padding.</returns>
    private static (double Top, double Bottom) RowPadding(int depth)
    {
        return depth == 0 ? (3, 2) : (1, 1);
    }

    /// <summary>Draws a section's heading band: its title as a level 3 heading and, when given, its count at the end.</summary>
    /// <param name="grid">The record's main grid.</param>
    /// <param name="section">The section whose heading is drawn.</param>
    private void AddSectionHeading(Grid grid, RecordSection section)
    {
        var row = AddRow(grid);
        Place(grid, new Border { Background = _headerBrush, IsHitTestVisible = false }, row, 0, 3);

        var line = new Grid { IsHitTestVisible = false };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = new TextBlock
        {
            Text = section.Title,
            Style = _bodyStrongStyle,
            Margin = new Thickness(8, 5, 0, 7)
        };
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level3);
        line.Children.Add(title);
        if (section.Count is { } count)
        {
            var countText = new TextBlock
            {
                Text = count.ToString("N0", _numberCulture),
                Style = _captionStyle,
                Foreground = _secondaryBrush,
                Margin = new Thickness(8, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(countText, 1);
            line.Children.Add(countText);
        }

        Place(grid, line, row, 0, 3);
    }

    /// <summary>Draws a list of fields, one row each, and states how many are left out of a capped child list.</summary>
    /// <param name="grid">The grid receiving the rows.</param>
    /// <param name="fields">The fields in display order.</param>
    /// <param name="depth">0 for a section's own rows, 1 and up for child rows.</param>
    /// <param name="siblings">The banding rows of this list.</param>
    /// <param name="bands">The section's bands.</param>
    private void AddRows(Grid grid, IReadOnlyList<RecordField> fields, int depth, List<RecordBandNode> siblings,
        RecordSectionBands bands)
    {
        // A section's own rows are all drawn. Only the rows under an expandable row are capped.
        var drawn = depth == 0 ? fields.Count : RecordChildCap.Rendered(fields.Count);
        for (var index = 0; index < drawn; index++)
        {
            var field = fields[index];
            if (field.Children.Count > 0)
            {
                AddExpandableRow(grid, field, depth, siblings, bands);
            }
            else
            {
                AddSimpleRow(grid, field, depth, siblings, bands);
            }
        }

        if (drawn < fields.Count)
        {
            AddMoreRow(grid, fields.Count, siblings, bands);
        }
    }

    /// <summary>Draws a field without children: its name, then its value as text, as a link or as a code block.</summary>
    /// <param name="grid">The grid receiving the row.</param>
    /// <param name="field">The field to draw.</param>
    /// <param name="depth">0 for a section's own rows, 1 and up for child rows.</param>
    /// <param name="siblings">The banding rows of this list.</param>
    /// <param name="bands">The section's bands.</param>
    private void AddSimpleRow(Grid grid, RecordField field, int depth, List<RecordBandNode> siblings,
        RecordSectionBands bands)
    {
        if (field.IsCode && field.LinkTarget is null && !string.IsNullOrEmpty(field.Value))
        {
            AddCodeRows(grid, field, depth, siblings, bands);
            return;
        }

        var row = AddRow(grid);
        AddBand(grid, row, new RecordBandNode(), siblings, bands);
        var hasName = !string.IsNullOrEmpty(field.Name);
        if (hasName)
        {
            Place(grid, CreateNameText(field.Name, depth, true), row, 1, 1);
        }

        // A value without a name starts where the names start and may run across both columns.
        var column = hasName ? 2 : 1;
        var span = hasName ? 1 : 2;
        if (field.LinkTarget is { } target)
        {
            Place(grid, CreateLink(field, target, depth), row, column, span);
        }
        else
        {
            Place(grid, CreateValueText(field.Value, depth, true), row, column, span);
        }
    }

    /// <summary>Draws a field with children: a chevron, its name and summary, and one button that opens the row.</summary>
    /// <param name="grid">The grid receiving the row.</param>
    /// <param name="field">The field to draw.</param>
    /// <param name="depth">0 for a section's own rows, 1 and up for child rows.</param>
    /// <param name="siblings">The banding rows of this list.</param>
    /// <param name="bands">The section's bands.</param>
    private void AddExpandableRow(Grid grid, RecordField field, int depth, List<RecordBandNode> siblings,
        RecordSectionBands bands)
    {
        var headerRow = AddRow(grid);
        var node = new RecordBandNode { IsExpanded = field.IsExpandedByDefault };
        AddBand(grid, headerRow, node, siblings, bands);
        var expansion = new RecordRowExpansion(field.IsExpandedByDefault);

        // The chevron and the texts take no pointer: the expander behind them receives every click on the row,
        // the keyboard focus and the expand and collapse requests of assistive technology.
        var glyph = new FontIcon
        {
            Glyph = expansion.Glyph,
            FontSize = 12,
            Width = 14,
            Margin = new Thickness(4, 0, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = _secondaryBrush,
            IsHitTestVisible = false
        };
        AutomationProperties.SetAccessibilityView(glyph, AccessibilityView.Raw);

        // The child rows span the whole row so their bands do; their own gutter keeps the texts indented.
        var container = new Border { Margin = new Thickness(0, 0, 0, 4), Visibility = Visibility.Collapsed };
        var expander = new RecordRowExpander(expansion, RecordRowExpansion.AccessibleName(field.Name, field.Value),
            (expanded, buildContent) =>
            {
                if (buildContent)
                {
                    container.Child = BuildChildren(field, depth + 1, node.Children, bands);
                }

                container.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
                glyph.Glyph = expansion.Glyph;
                node.IsExpanded = expanded;
                bands.Apply(_bandBrush);
            });

        // Above the row's band and behind its chevron and texts.
        Place(grid, expander, headerRow, 0, 3);
        Place(grid, glyph, headerRow, 0, 1);
        var hasName = !string.IsNullOrEmpty(field.Name);
        if (hasName)
        {
            Place(grid, CreateNameText(field.Name, depth, false), headerRow, 1, 1);
        }

        var column = hasName ? 2 : 1;
        var span = hasName ? 1 : 2;
        if (field.LinkTarget is { } target)
        {
            // The link stays above the expander, so it navigates while the rest of the row folds.
            Place(grid, CreateLink(field, target, depth), headerRow, column, span);
        }
        else
        {
            var summary = CreateValueText(field.Value, depth, false);
            summary.Foreground = _secondaryBrush;
            Place(grid, summary, headerRow, column, span);
        }

        Place(grid, container, AddRow(grid), 0, 3);
        if (field.IsExpandedByDefault)
        {
            container.Child = BuildChildren(field, depth + 1, node.Children, bands);
            container.Visibility = Visibility.Visible;
        }
    }

    /// <summary>Builds the rows under an expandable row in a grid of their own, indented one level further.</summary>
    /// <param name="field">The expandable field.</param>
    /// <param name="depth">The depth of the child rows, 1 and up.</param>
    /// <param name="siblings">The banding rows under the expandable row.</param>
    /// <param name="bands">The section's bands.</param>
    /// <returns>The child rows' grid.</returns>
    private Grid BuildChildren(RecordField field, int depth, List<RecordBandNode> siblings, RecordSectionBands bands)
    {
        var grid = CreateRowGrid(GutterWidth + (ChildIndent * depth));
        AddRows(grid, field.Children, depth, siblings, bands);
        return grid;
    }

    /// <summary>Draws a code value: its name as a banded label row, then the code in a monospace block of its own.</summary>
    /// <param name="grid">The grid receiving the rows.</param>
    /// <param name="field">The code field.</param>
    /// <param name="depth">0 for a section's own rows, 1 and up for child rows.</param>
    /// <param name="siblings">The banding rows of this list.</param>
    /// <param name="bands">The section's bands.</param>
    private void AddCodeRows(Grid grid, RecordField field, int depth, List<RecordBandNode> siblings,
        RecordSectionBands bands)
    {
        var hasName = !string.IsNullOrEmpty(field.Name);
        if (hasName)
        {
            var labelRow = AddRow(grid);
            AddBand(grid, labelRow, new RecordBandNode(), siblings, bands);
            Place(grid, CreateNameText(field.Name, depth, true), labelRow, 1, 2);
        }

        // The block is a surface of its own, not a line of the banding. Long lines scroll instead of wrapping.
        var code = new TextBlock
        {
            Text = field.Value,
            Style = _bodyStyle,
            FontFamily = new FontFamily("Consolas"),
            TextWrapping = TextWrapping.NoWrap,
            IsTextSelectionEnabled = true
        };
        var scroller = new ScrollViewer
        {
            Content = code,
            MaxHeight = CodeBlockMaxHeight,
            HorizontalScrollMode = ScrollMode.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollMode = ScrollMode.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        if (hasName)
        {
            AutomationProperties.SetName(scroller, field.Name);
        }

        var block = new Border
        {
            Child = scroller,
            Background = _bandBrush,
            BorderBrush = _headerBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(0, 2, 4, 6)
        };
        Place(grid, block, AddRow(grid), 1, 2);
    }

    /// <summary>Draws the final row of a capped child list: how many rows exist beyond the ones drawn.</summary>
    /// <param name="grid">The child rows' grid.</param>
    /// <param name="total">The number of children the expandable row has.</param>
    /// <param name="siblings">The banding rows of this list.</param>
    /// <param name="bands">The section's bands.</param>
    private void AddMoreRow(Grid grid, int total, List<RecordBandNode> siblings, RecordSectionBands bands)
    {
        // A row the reader sees: it takes a band and its place in the section's alternation.
        var row = AddRow(grid);
        AddBand(grid, row, new RecordBandNode(), siblings, bands);
        Place(grid, new TextBlock
        {
            Text = RecordChildCap.Describe(_moreRowsFormat, total, _numberCulture),
            Style = _captionStyle,
            Foreground = _secondaryBrush,
            FontStyle = FontStyle.Italic,
            Padding = new Thickness(0, 2, 4, 1),
            TextWrapping = TextWrapping.Wrap
        }, row, 1, 2);
    }

    /// <summary>Creates a field's name in secondary body text.</summary>
    /// <param name="name">The field's name.</param>
    /// <param name="depth">0 for a section's own rows, 1 and up for child rows.</param>
    /// <param name="selectable">False on an expandable row, where the text must pass clicks to the expander.</param>
    /// <returns>The name text.</returns>
    private TextBlock CreateNameText(string name, int depth, bool selectable)
    {
        var (top, bottom) = RowPadding(depth);
        return new TextBlock
        {
            Text = name,
            Style = _bodyStyle,
            Foreground = _secondaryBrush,
            Padding = new Thickness(0, top, 16, bottom),
            IsTextSelectionEnabled = selectable,
            IsHitTestVisible = selectable
        };
    }

    /// <summary>Creates a field's value in body text that wraps inside the value column.</summary>
    /// <param name="value">The field's value.</param>
    /// <param name="depth">0 for a section's own rows, 1 and up for child rows.</param>
    /// <param name="selectable">False on an expandable row, where the text must pass clicks to the expander.</param>
    /// <returns>The value text.</returns>
    private TextBlock CreateValueText(string value, int depth, bool selectable)
    {
        var (top, bottom) = RowPadding(depth);
        return new TextBlock
        {
            Text = value,
            Style = _bodyStyle,
            Padding = new Thickness(0, top, 4, bottom),
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = selectable,
            IsHitTestVisible = selectable
        };
    }

    /// <summary>Creates a field's value as an underlined link that reports the field's target when invoked.</summary>
    /// <param name="field">The linked field.</param>
    /// <param name="target">The field's non-null target.</param>
    /// <param name="depth">0 for a section's own rows, 1 and up for child rows.</param>
    /// <returns>The link, named by its text for assistive technology.</returns>
    private HyperlinkButton CreateLink(RecordField field, object target, int depth)
    {
        var link = new HyperlinkButton
        {
            Content = new TextBlock
            {
                Text = field.Value,
                Style = _bodyStyle,
                TextDecorations = TextDecorations.Underline,
                TextWrapping = TextWrapping.Wrap
            },
            Padding = new Thickness(0),
            MinWidth = 0,
            MinHeight = 0,
            Background = _transparentBrush,
            BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Left,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Margin = depth == 0 ? new Thickness(0, 2, 4, 2) : new Thickness(0, 0, 4, 0)
        };
        AutomationProperties.SetName(link, field.Value);
        if (!string.IsNullOrEmpty(field.LinkToolTip))
        {
            ToolTipService.SetToolTip(link, field.LinkToolTip);
            AutomationProperties.SetHelpText(link, field.LinkToolTip);
        }

        link.Click += (_, _) => LinkInvoked?.Invoke(this, new RecordLinkInvokedEventArgs(target));
        return link;
    }

    /// <summary>Derives the band, heading and secondary text brushes from the theme the view is shown in.</summary>
    /// <remarks>The brushes are shared by every row, so changing their colors recolors the whole record at once.</remarks>
    private void RefreshThemeBrushes()
    {
        var primary = RecordThemeColors.Primary(this);
        _bandBrush.Color = primary;
        _headerBrush.Color = primary;
        _secondaryBrush.Color = RecordThemeColors.Secondary(this);
    }

    /// <summary>Follows a change of the window's or the system's theme.</summary>
    /// <param name="sender">This view.</param>
    /// <param name="args">The theme notification.</param>
    private void OnActualThemeChanged(FrameworkElement sender, object args)
    {
        RefreshThemeBrushes();
    }

    /// <summary>Reads the theme again once the view is in a window, where its own theme is known.</summary>
    /// <param name="sender">This view.</param>
    /// <param name="args">The mount notification.</param>
    private void OnLoaded(object sender, RoutedEventArgs args)
    {
        RefreshThemeBrushes();
    }
}
