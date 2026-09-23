using System.Globalization;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Script;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AweMultitool;

/// <summary>
///     The details pane. What it shows follows the selection: a level's summary, an entity's wiring and
///     properties, a table's decoded text, or one line's fields.
/// </summary>
public sealed partial class ScriptsTab
{
    private void ResetDetails()
    {
        ResetDialogueAudio();
        UiText.Bind(DetailsName, TextBlock.TextProperty, "Common.NothingSelected");
        DetailsCaption.Visibility = Visibility.Collapsed;
        DetailsFacts.Children.Clear();
        LinksPanel.Children.Clear();
        LinksSection.Visibility = Visibility.Collapsed;
        IncomingPanel.Children.Clear();
        IncomingSection.Visibility = Visibility.Collapsed;
        PropertiesPanel.Children.Clear();
        PropertiesSection.Visibility = Visibility.Collapsed;
        TableText.Text = "";
        TextSection.Visibility = Visibility.Collapsed;
        DetailsNote.Visibility = Visibility.Collapsed;
    }

    /// <summary>
    ///     What the pane shows when no item is selected: the summary of whatever file is open. Called
    ///     whenever the selection clears, so the pane can never contradict the list beside it.
    /// </summary>
    private void ShowCurrentFileDetails()
    {
        if (_currentTable is { } table)
        {
            ShowTableDetails(table);
        }
        else if (_currentLevel is { } level)
        {
            ShowLevelDetails(level);
        }
        else
        {
            ResetDetails();
        }
    }

    private void SetCaption(string text)
    {
        DetailsCaption.Text = text;
        DetailsCaption.Visibility = Visibility.Visible;
    }

    private void SetNote(string text)
    {
        DetailsNote.Text = text;
        DetailsNote.Visibility = Visibility.Visible;
    }

    private void ShowLevelDetails(GamScriptLevel entry)
    {
        ResetDetails();
        UiText.SetValue(DetailsName, TextBlock.TextProperty, entry.FileName);
        SetCaption($"level id '{entry.Level.LevelId}'");

        TabChrome.AddLocalizedFact(DetailsFacts, "Fact.Objects",
            entry.Level.Objects.Count.ToString("N0", CultureInfo.CurrentCulture));
        if (_catalog is { } catalog)
        {
            var links = catalog.Links.Count(link => ReferenceEquals(link.SourceLevel, entry));
            TabChrome.AddLocalizedFact(DetailsFacts, "Fact.Links", links.ToString("N0", CultureInfo.CurrentCulture));
        }

        SetNote("Select an object to see its wiring: the links it makes, and who points back at it.");
    }

    private void ShowObjectDetails(ScriptObjectRow row)
    {
        if (_catalog is not { } catalog || _currentLevel is not { } level)
        {
            return;
        }

        ResetDetails();
        var entity = row.Entity;
        UiText.SetValue(DetailsName, TextBlock.TextProperty, entity.Tag);
        SetCaption(
            $"{entity.ClassCode} · {GamClassTable.ForFile(level.Path).Find(entity.ClassCode)?.Class ?? "unregistered"}" +
            $" · object #{row.Index} · {level.FileName}");

        AddLevelLink(catalog, entity);
        foreach (var link in catalog.OutgoingFrom(level, row.Index))
        {
            LinksPanel.Children.Add(OutgoingEntry(link));
        }

        LinksSection.Visibility = LinksPanel.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        foreach (var link in catalog.IncomingTo(level, row.Index))
        {
            IncomingPanel.Children.Add(IncomingLink(level, link));
        }

        IncomingSection.Visibility =
            IncomingPanel.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        foreach (var property in entity.Properties)
        {
            TabChrome.AddFact(PropertiesPanel, property.Name, property.Display());
        }

        TabChrome.AddLocalizedFact(PropertiesPanel, "Fact.Checksum",
            "0x" + entity.Checksum.ToString("X8", CultureInfo.InvariantCulture) +
            (entity.IsChecksumValid ? "" : " — does not verify"));
        PropertiesSection.Visibility = Visibility.Visible;
    }

    /// <summary>
    ///     The door idiom: an object whose <c>LevelName</c> names another <c>.gam</c> is a passage, so
    ///     the level itself is offered as a destination.
    /// </summary>
    private void AddLevelLink(GamScriptCatalog catalog, GamObject entity)
    {
        var name = entity.GetText("LevelName");
        if (GamScriptCatalog.IsSentinel(name))
        {
            return;
        }

        if (catalog.FindLevel(name, _currentLevel) is { } target)
        {
            if (ReferenceEquals(target, _currentLevel))
            {
                // level6's cheat door names its own file; a jump to where the user already stands
                // would only clear their selection.
                LinksPanel.Children.Add(Plain($"LevelName → {target.FileName} (this level)"));
                return;
            }

            LinksPanel.Children.Add(NewLink(
                $"LevelName → {target.FileName}",
                () => JumpTo(target, -1, push: true)));
            return;
        }

        // 'RETURN' and friends: a keyword the engine treats specially, not a file.
        LinksPanel.Children.Add(Plain($"LevelName → {name}"));
    }

    /// <summary>
    ///     One row in the outgoing list, shaped by what the reference names: a jump for a data row,
    ///     dimmed text for the targets no row can hold — the engine-spawned Goddard, the suspected
    ///     patrol keywords — and a dangling marker only for the genuinely stale.
    /// </summary>
    private UIElement OutgoingEntry(GamScriptLink link) => link.Kind switch
    {
        GamScriptTargetKind.Entity => OutgoingLink(link),
        GamScriptTargetKind.CodeSpawned => Plain(
            $"{link.Property} → {link.TargetTag} — {link.CodeSpawnedClass}, spawned by the engine"),
        GamScriptTargetKind.Keyword => Plain(
            $"{link.Property} → {link.TargetTag} — engine keyword (suspected)"),
        _ => Plain($"{link.Property} → {link.TargetTag} — no entity holds this tag")
    };

    private HyperlinkButton OutgoingLink(GamScriptLink link)
    {
        var cross = link.IsCrossLevel ? $" · {link.TargetLevel!.Stem}" : "";
        var others = link.OtherCandidateLevels > 0 ? $" (+{link.OtherCandidateLevels} other level(s))" : "";

        return NewLink(
            $"{link.Property} → {link.Target!.Tag}{cross}{others}",
            () => JumpTo(link.TargetLevel!, link.TargetIndex, push: true));
    }

    private HyperlinkButton IncomingLink(GamScriptLevel current, GamScriptLink link)
    {
        var cross = ReferenceEquals(link.SourceLevel, current) ? "" : $" · {link.SourceLevel.Stem}";

        return NewLink(
            $"{link.Source.Tag} · {link.Property}{cross}",
            () => JumpTo(link.SourceLevel, link.SourceIndex, push: true));
    }

    private void ShowTableDetails(ScriptTableRow row)
    {
        ResetDetails();
        UiText.SetValue(DetailsName, TextBlock.TextProperty, row.DisplayName);
        SetCaption(row.Table.Kind == ScriptTableKind.Dialogue ? "dialogue table" : "script table");

        TabChrome.AddLocalizedFact(DetailsFacts, "Fact.File", Path.GetFileName(row.Path));
        TabChrome.AddLocalizedFact(DetailsFacts, "Fact.Lines", row.Table.Lines.Count.ToString("N0", CultureInfo.CurrentCulture));

        if (row.Table.IsEmpty)
        {
            SetNote("One of the five shipped tables that declare no lines at all.");
            return;
        }

        TableText.Text = row.Table.ToText();
        TextSection.Visibility = Visibility.Visible;
    }

    private void ShowLineDetails(ScriptLineRow row)
    {
        ResetDetails();
        TrackDialogue(ShowDialogueAudioAsync(row));
        UiText.Bind(DetailsName, TextBlock.TextProperty, "Common.Line", row.Line.Index);
        if (_currentTable is { } table)
        {
            SetCaption(table.DisplayName);
        }

        TabChrome.AddLocalizedFact(DetailsFacts, "Fact.Text", row.Line.Text);
        TabChrome.AddLocalizedFact(DetailsFacts, "Fact.Bytes", row.Line.ByteCount.ToString("N0", CultureInfo.CurrentCulture));

        if (row.Line.Fields.Count > 1)
        {
            for (var i = 0; i < row.Line.Fields.Count; i++)
            {
                TabChrome.AddFact(PropertiesPanel, $"Field {i}", row.Line.Fields[i]);
            }

            PropertiesSection.Visibility = Visibility.Visible;
        }
    }

    private static HyperlinkButton NewLink(string text, Action navigate)
    {
        var button = new HyperlinkButton
        {
            Content = text,
            Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        button.Click += (_, _) => navigate();
        return button;
    }

    /// <summary>A non-navigable entry in a links list, dimmed so the difference reads at a glance.</summary>
    private static TextBlock Plain(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Opacity = 0.6
    };
}
