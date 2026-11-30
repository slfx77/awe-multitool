using System.Globalization;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Script;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Checks the production script field adapter against authored properties and displayed lines without WinUI or file I/O.</summary>
public sealed class ScriptSearchFieldsTests
{
    /// <summary>Finds an original object through its name, class summary, link or every occurrence of an authored property.</summary>
    /// <param name="query">A literal case-insensitive fragment in one legacy search field.</param>
    [Theory]
    [InlineData("switchALPHA")]
    [InlineData("swt1")]
    [InlineData("toggleOBJECT")]
    [InlineData("DoorTarget")]
    [InlineData("markerNAME")]
    [InlineData("Amber Key")]
    [InlineData("Second Marker")]
    public void ObjectsSearchCaptionsAndAllAuthoredProperties(string query)
    {
        var target = MakeObject("SWT1", "SwitchAlpha",
            Text("ToggleObject", "DoorTarget"), Text("MarkerName", "Amber Key"), Text("MarkerName", "Second Marker"));
        var other = MakeObject("EXT1", "SpareAlpha");
        using var browser = CreateObjects();
        browser.ReplaceItems([other, target]);
        browser.SetFilter(query);
        Assert.Same(target, Assert.Single(browser.VisibleItems));
    }

    /// <summary>Uses the property's existing invariant display rather than localizing numeric search tokens.</summary>
    [Fact]
    public void NumericPropertiesRetainInvariantDisplay()
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var target = MakeObject("SWT1", "SwitchAlpha",
                new GamProperty { Name = "Rate", Kind = GamValueKind.Real, Raw = [0x41, 0x48, 0, 0] },
                new GamProperty { Name = "Count", Kind = GamValueKind.Word, Raw = [0, 0, 0, 37] });
            using var browser = CreateObjects();
            browser.ReplaceItems([target]);
            browser.SetFilter("12.5");
            Assert.Same(target, Assert.Single(browser.VisibleItems));
            browser.SetFilter("12,5");
            Assert.Empty(browser.VisibleItems);
            browser.SetFilter("37");
            Assert.Same(target, Assert.Single(browser.VisibleItems));
        }
        finally { CultureInfo.CurrentCulture = originalCulture; }
    }

    /// <summary>Stops before an unneeded invalid payload when a preceding caption, summary or property name matches.</summary>
    /// <param name="query">A field whose original short-circuit position precedes value formatting.</param>
    [Theory]
    [InlineData("SwitchAlpha")]
    [InlineData("SWT1")]
    [InlineData("UnformattedPayload")]
    public void EarlierFieldMatchDoesNotFormatLaterPayload(string query)
    {
        var target = MakeObject("SWT1", "SwitchAlpha",
            new GamProperty { Name = "UnformattedPayload", Kind = GamValueKind.Flags, Raw = null! });
        using var browser = CreateObjects();
        browser.ReplaceItems([target]);
        browser.SetFilter(query);
        Assert.Same(target, Assert.Single(browser.VisibleItems));
        Assert.Throws<ArgumentNullException>(() => browser.SetFilter("not present"));
    }

    /// <summary>Searches a line's displayed text without adding index, byte-count or parsed-field metadata.</summary>
    [Fact]
    public void LinesSearchOnlyDisplayedText()
    {
        var line = new ScriptLine
        {
            Index = 4729,
            Text = "speaker Navigation silence",
            Fields = ["not-displayed-field"],
            ByteCount = 8137,
            EndsWithNewLine = true
        };
        using var browser = new BrowserFilterController<ScriptLine>(item => ScriptSearchFields.ForLine(item.Text));
        browser.ReplaceItems([line]);
        browser.SetFilter("NAVIGATION");
        Assert.Same(line, Assert.Single(browser.VisibleItems));
        browser.SetFilter("4729");
        Assert.Empty(browser.VisibleItems);
        browser.SetFilter("8137");
        Assert.Empty(browser.VisibleItems);
        browser.SetFilter("not-displayed-field");
        Assert.Empty(browser.VisibleItems);
    }

    /// <summary>Includes the GUI's existing empty-line display fallback without changing raw script text.</summary>
    [Fact]
    public void EmptyLineFallbackRemainsSearchable()
    {
        using var browser = new BrowserFilterController<string>(ScriptSearchFields.ForLine);
        browser.ReplaceItems(["(empty)", "Navigation silence"]);
        browser.SetFilter("EMPTY");
        Assert.Equal("(empty)", Assert.Single(browser.VisibleItems));
    }

    /// <summary>Uses the same production field producer as the native script list while borrowing original parsed objects.</summary>
    /// <returns>A shared controller whose field interpretation belongs to AWE.</returns>
    private static BrowserFilterController<GamObject> CreateObjects() =>
        new(entity => ScriptSearchFields.ForObject(entity, entity.Tag, entity.ClassCode));

    /// <summary>Creates an owned parsed object, keeping repeated authored property names in order.</summary>
    /// <param name="classCode">The class used in the displayed summary.</param><param name="tag">The displayed object name.</param>
    /// <param name="properties">Additional authored properties, including intentional duplicate names.</param>
    /// <returns>An original object with no source-file or preview dependency.</returns>
    private static GamObject MakeObject(string classCode, string tag, params GamProperty[] properties) =>
        new(classCode, [Text("ObjectTag", tag), .. properties], 0, true);

    /// <summary>Creates an authored text property with the parser's decoded text representation.</summary>
    /// <param name="name">The exact property name.</param><param name="value">Its decoded display value.</param>
    /// <returns>A text property requiring no source read or numeric conversion.</returns>
    private static GamProperty Text(string name, string value) =>
        new() { Name = name, Kind = GamValueKind.Text, Text = value, Raw = [] };
}
