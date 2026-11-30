using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Checks portable level discovery and shared search using actual synthetic container directories.</summary>
public sealed class LevelBrowserCatalogTests
{
    private static readonly (int Id, string Name)[] SingleShape = [(4, "piece")];
    private static readonly (int Id, string Name)[] DuplicateShapes = [(1729, "wheel"), (7, "wheel")];
    private static readonly string[] CatalogNames =
        ["alpha", "space", "Zeta", "Apple · piece", "kits · wheel_1729", "kits · wheel_7", "bluesky3", "nightsky"];
    private static readonly string[] ScenarioNames = ["Level5", "Level5D", "Level5e", "Promotion"];
    private static readonly string[] SearchQueries =
        ["DISPLAY-TOKEN", "SUMMARY-TOKEN", "CONTAINER-PATH", "Level", "Levels", "GEOMETRY-STEM", "POPULATION-STEM", "ENTITY-FOLDER", "1729", "314"];

    /// <summary>Kind and alphabetical ordering preserve scenario precedence, sky containers and individual prop identifiers.</summary>
    [Fact]
    public void ScanClassifiesAndOrdersActualContainerOccurrences()
    {
        using var directory = new ModelExportTestDirectory();
        PopulateFirstGame(directory.Root);
        var rows = LevelBrowserCatalog.Scan(directory.Root, TestContext.Current.CancellationToken);
        Assert.Equal(CatalogNames, rows.Select(static row => row.DisplayName));
        Assert.Equal(3, rows.Count(static row => row.Kind == ContainerKind.Level));
        Assert.Equal(3, rows.Count(static row => row.Kind == ContainerKind.Prop));
        Assert.Equal(2, rows.Count(static row => row.Kind == ContainerKind.Sky));
        var alpha = rows[0];
        Assert.Equal("2 shape(s), 1 texture(s)", alpha.Summary);
        Assert.Equal(2, alpha.ShapeCount);
        Assert.Equal(-1, alpha.ShapeId);
        Assert.Null(alpha.ShapeOrdinal);
        Assert.Equal("Levels", alpha.Group);
        Assert.Equal(Path.Combine(directory.Root, "omt", "Alpha.omt"), alpha.Path);
        Assert.Equal(Path.Combine(directory.Root, "gam", "alpha.gam"), alpha.Scenario!.EntityFilePath);
        Assert.Equal(alpha.Path, alpha.Scenario.ContainerPath);
        Assert.Equal(ContainerKind.Level, rows[1].Kind);
        Assert.NotNull(rows[1].Scenario);
        var firstProp = rows[4];
        var secondProp = rows[5];
        Assert.Equal(1729, firstProp.ShapeId);
        Assert.Equal(7, secondProp.ShapeId);
        Assert.Equal(0, firstProp.ShapeOrdinal);
        Assert.Equal(1, secondProp.ShapeOrdinal);
        Assert.Equal(firstProp.Path, secondProp.Path);
        Assert.NotSame(firstProp, secondProp);
        Assert.Equal("Props", firstProp.Group);
        Assert.Equal("prop from kits.omt", firstProp.Summary);
        Assert.Equal(1, firstProp.ShapeCount);
        Assert.Null(firstProp.Scenario);
        Assert.Equal("sky · 2 texture(s)", rows[6].Summary);
        Assert.Equal("Skies", rows[6].Group);
        Assert.Equal(-1, rows[6].ShapeId);
        Assert.All(rows.Where(static row => row.Kind != ContainerKind.Prop), static row => Assert.Null(row.ShapeOrdinal));
        Assert.Null(rows[6].Scenario);
    }

    /// <summary>Repeated shape identifiers and labels retain different full-directory positions after nonshape entries and sorting.</summary>
    [Fact]
    public void ScanRetainsOriginalDirectoryOrdinalsForDuplicatePropIds()
    {
        using var directory = new ModelExportTestDirectory();
        CreateInstallation(directory.Root, sequel: false);
        var source = WriteContainer(directory.Root, "kits.omt", [(1729, "wheel"), (1729, "wheel"), (7, "axle")],
            textures: 2, texturesFirst: true);
        var rows = LevelBrowserCatalog.Scan(directory.Root, TestContext.Current.CancellationToken);
        Assert.Equal(["kits · axle", "kits · wheel_1729", "kits · wheel_1729"], rows.Select(static row => row.DisplayName));
        Assert.Equal([4, 2, 3], rows.Select(static row => row.ShapeOrdinal!.Value));
        Assert.Equal([7, 1729, 1729], rows.Select(static row => row.ShapeId));
        Assert.All(rows, row =>
        {
            Assert.Equal(source, row.Path);
            Assert.Equal(ContainerKind.Prop, row.Kind);
            Assert.Equal(1, row.ShapeCount);
            Assert.Equal("prop from kits.omt", row.Summary);
            Assert.Null(row.Scenario);
        });
        Assert.Equal(3, rows.Select(static row => (row.Path, row.ShapeOrdinal)).Distinct().Count());
        using var browser = new BrowserFilterController<LevelEntry>(LevelBrowserCatalog.SearchFields);
        browser.ReplaceItems(rows);
        browser.SetFilter("wheel");
        Assert.Collection(browser.VisibleItems, row => Assert.Same(rows[1], row), row => Assert.Same(rows[2], row));
    }

    /// <summary>The sequel retains each mapped population and rejects a misleading same-stem container pairing.</summary>
    [Fact]
    public void ScanKeepsMappedScenarioIdentity()
    {
        using var directory = new ModelExportTestDirectory();
        CreateInstallation(directory.Root, sequel: true);
        var shared = WriteContainer(directory.Root, "level5.omt", DuplicateShapes, 1);
        var bonus = WriteContainer(directory.Root, "Bonus01.omt", SingleShape);
        var unrelated = WriteContainer(directory.Root, "promotion.omt", SingleShape);
        foreach (var name in ScenarioNames)
            File.WriteAllText(Path.Combine(directory.Root, "gam", name + ".gam"), string.Empty);
        var rows = LevelBrowserCatalog.Scan(directory.Root, TestContext.Current.CancellationToken);
        var scenarios = rows.Where(static row => row.Kind == ContainerKind.Level).ToArray();
        Assert.Equal(ScenarioNames, scenarios.Select(static row => row.DisplayName));
        Assert.Equal(4, scenarios.Select(static row => row.Scenario!.EntityFilePath).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        for (var index = 0; index < 3; index++)
        {
            Assert.Equal(shared, scenarios[index].Path);
            Assert.Equal(shared, scenarios[index].Scenario!.ContainerPath);
            Assert.Equal(2, scenarios[index].ShapeCount);
            Assert.Equal(Path.Combine(directory.Root, "gam", ScenarioNames[index] + ".gam"), scenarios[index].Scenario!.EntityFilePath);
        }
        Assert.Equal("scenario on level5.omt · 2 shape(s), 1 texture(s)", scenarios[1].Summary);
        Assert.Equal(bonus, scenarios[3].Path);
        Assert.Equal("scenario on Bonus01.omt · 1 shape(s), 0 texture(s)", scenarios[3].Summary);
        var prop = Assert.Single(rows, static row => row.Kind == ContainerKind.Prop);
        Assert.Equal(unrelated, prop.Path);
        Assert.Null(prop.Scenario);
    }

    /// <summary>Opening a disc parent scans only the installed subtree, excluding installer duplicates.</summary>
    [Fact]
    public void ScanUsesInstalledRoot()
    {
        using var directory = new ModelExportTestDirectory();
        var installed = Path.Combine(directory.Root, "DATA1");
        CreateInstallation(installed, sequel: false);
        var retained = WriteContainer(installed, "kits.omt", SingleShape);
        WriteContainer(directory.Root, "installer-copy.omt", DuplicateShapes);
        var row = Assert.Single(LevelBrowserCatalog.Scan(directory.Root, TestContext.Current.CancellationToken));
        Assert.Equal(retained, row.Path);
        Assert.Equal("kits · piece", row.DisplayName);
    }

    /// <summary>Cancellation precedes source lookup, while a missing uncanceled root remains an observable scan failure.</summary>
    [Fact]
    public void ScanCancellationAndRootFailureKeepTheirContracts()
    {
        using var directory = new ModelExportTestDirectory();
        var canceled = new CancellationToken(canceled: true);
        var failure = Assert.Throws<OperationCanceledException>(() => LevelBrowserCatalog.Scan(directory.Root, canceled));
        Assert.Equal(canceled, failure.CancellationToken);
        Assert.False(Directory.Exists(directory.Root));
        Assert.Throws<DirectoryNotFoundException>(() => LevelBrowserCatalog.Scan(directory.Root, TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(directory.Root));
    }

    /// <summary>Search reaches source identities and invariant numeric fields without reading files or replacing a row.</summary>
    [Fact]
    public void SearchFieldsExposeScenarioIdentityAndInvariantNumbers()
    {
        var target = new LevelEntry
        {
            DisplayName = "display-token",
            Summary = "summary-token",
            Path = "container-path.omt",
            Kind = ContainerKind.Level,
            ShapeId = 1729,
            ShapeCount = 314,
            Scenario = new LevelScenario("geometry-stem.omt", Path.Combine("entity-folder", "population-stem.gam"))
        };
        var decoy = new LevelEntry { DisplayName = "decoy", Summary = "other", Path = "other.omt", Kind = ContainerKind.Prop };
        using var browser = new BrowserFilterController<LevelEntry>(LevelBrowserCatalog.SearchFields);
        browser.ReplaceItems([decoy, target]);
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ar-SA");
            foreach (var query in SearchQueries)
            {
                browser.SetFilter(query);
                Assert.Same(target, Assert.Single(browser.VisibleItems));
            }
            Assert.Contains("1729", LevelBrowserCatalog.SearchFields(target));
            Assert.Contains("314", LevelBrowserCatalog.SearchFields(target));
            Assert.DoesNotContain("-1", LevelBrowserCatalog.SearchFields(decoy));
        }
        finally { CultureInfo.CurrentCulture = previousCulture; }
    }

    /// <summary>Search and category predicates preserve the catalog's order and exact source rows through filter changes.</summary>
    [Fact]
    public void SharedFilterKeepsCatalogReferencesAndCategoryProjection()
    {
        using var directory = new ModelExportTestDirectory();
        PopulateFirstGame(directory.Root);
        var rows = LevelBrowserCatalog.Scan(directory.Root, TestContext.Current.CancellationToken);
        using var browser = new BrowserFilterController<LevelEntry>(LevelBrowserCatalog.SearchFields);
        var kinds = new BrowserTypeFilterSelection();
        kinds.ReplaceOptions(LevelBrowserCatalog.CreateTypeFilterOptions(rows));
        Assert.Equal([3L, 3L, 2L], kinds.Options.Select(static option => option.Count));
        browser.ReplaceItems(rows);
        var visible = browser.VisibleItems;
        kinds.SelectAll(false);
        kinds.SetSelected(nameof(ContainerKind.Prop), true);
        browser.SetFilter("WHEEL", row => kinds.IsSelected(row.Kind.ToString()));
        Assert.Collection(visible, row => Assert.Same(rows[4], row), row => Assert.Same(rows[5], row));
        browser.SetFilter("1729", row => kinds.IsSelected(row.Kind.ToString()));
        Assert.Same(rows[4], Assert.Single(visible));
        kinds.SelectAll(false);
        kinds.SetSelected(nameof(ContainerKind.Level), true);
        browser.SetFilter("wheel", row => kinds.IsSelected(row.Kind.ToString()));
        Assert.Empty(visible);
        kinds.SelectAll(false);
        kinds.SetSelected(nameof(ContainerKind.Sky), true);
        browser.SetFilter(string.Empty, row => kinds.IsSelected(row.Kind.ToString()));
        Assert.Collection(visible, row => Assert.Same(rows[6], row), row => Assert.Same(rows[7], row));
        kinds.ReplaceOptions(LevelBrowserCatalog.CreateTypeFilterOptions([]));
        Assert.All(kinds.Options, static option => Assert.Equal(0, option.Count));
        Assert.Equal([nameof(ContainerKind.Sky)], kinds.SelectedIds);
        kinds.ReplaceOptions(LevelBrowserCatalog.CreateTypeFilterOptions(rows));
        Assert.Equal([nameof(ContainerKind.Sky)], kinds.SelectedIds);
        kinds.SelectAll(true);
        browser.SetFilter(string.Empty, row => kinds.IsSelected(row.Kind.ToString()));
        Assert.Same(visible, browser.VisibleItems);
        Assert.Equal(rows.Count, browser.SourceCount);
        Assert.Equal(rows.Count, visible.Count);
        for (var index = 0; index < rows.Count; index++) Assert.Same(rows[index], visible[index]);
    }

    /// <summary>Creates three scenarios, a duplicate-name prop kit, separate props and skies plus ignored nongeometry and malformed files.</summary>
    /// <param name="root">The isolated fixture installation.</param>
    private static void PopulateFirstGame(string root)
    {
        CreateInstallation(root, sequel: false);
        WriteContainer(root, "Zeta.omt", SingleShape, 2);
        WriteContainer(root, "Alpha.omt", DuplicateShapes, 1);
        WriteContainer(root, "space.omt", SingleShape);
        WriteContainer(root, "kits.omt", DuplicateShapes);
        WriteContainer(root, "Apple.omt", SingleShape);
        WriteContainer(root, "nightsky.omt", SingleShape);
        WriteContainer(root, "bluesky3.omt", DuplicateShapes, 2);
        WriteContainer(root, "textures.omt", [], 1);
        File.WriteAllText(Path.Combine(root, "omt", "broken.omt"), "invalid");
        File.WriteAllText(Path.Combine(root, "gam", "alpha.gam"), string.Empty);
        File.WriteAllText(Path.Combine(root, "gam", "Zeta.gam"), string.Empty);
        File.WriteAllText(Path.Combine(root, "gam", "space.gam"), string.Empty);
    }

    /// <summary>Creates the media directories and exact executable marker used by existing installation and game-table detection.</summary>
    /// <param name="root">The temporary installation path.</param>
    /// <param name="sequel">Whether the fixture uses the sequel's authoritative scenario mappings.</param>
    private static void CreateInstallation(string root, bool sequel)
    {
        Directory.CreateDirectory(Path.Combine(root, "png"));
        Directory.CreateDirectory(Path.Combine(root, "omt"));
        Directory.CreateDirectory(Path.Combine(root, "gam"));
        File.WriteAllText(Path.Combine(root, sequel ? "Neutron2.exe" : "Neutron.exe"), string.Empty);
    }

    /// <summary>Writes directory-only OMT metadata whose placeholder payload bytes are intentionally not decodable geometry.</summary>
    /// <param name="root">The temporary root containing an omt directory.</param>
    /// <param name="name">The container filename.</param>
    /// <param name="shapes">Authored shape ids and names, including duplicates.</param>
    /// <param name="textures">The number of texture directory entries.</param>
    /// <param name="texturesFirst">Whether nonshape entries precede the shape category in the complete directory.</param>
    /// <returns>The full source path for identity assertions.</returns>
    private static string WriteContainer(string root, string name, (int Id, string Name)[] shapes, int textures = 0,
        bool texturesFirst = false)
    {
        Directory.CreateDirectory(Path.Combine(root, "omt"));
        var path = Path.Combine(root, "omt", name);
        using var stream = File.Create(path);
        stream.Write("0MF2"u8);
        WriteWord(stream, 8);
        WriteWord(stream, 2);
        for (var category = 0; category < 2; category++)
        {
            if ((category == 0) == texturesFirst)
            {
                stream.Write("Canv"u8);
                WriteWord(stream, textures);
                for (var texture = 0; texture < textures; texture++) WriteEntry(stream, texture, "texture" + texture);
            }
            else
            {
                stream.Write("3DSh"u8);
                WriteWord(stream, shapes.Length);
                foreach (var shape in shapes) WriteEntry(stream, shape.Id, shape.Name);
            }
        }
        WriteWord(stream, 0);
        return path;
    }

    /// <summary>Writes an independently encoded directory entry pointing at a harmless byte inside the container header.</summary>
    /// <param name="stream">The owned fixture stream.</param>
    /// <param name="id">The original chunk identifier.</param>
    /// <param name="name">The short authored ASCII name.</param>
    private static void WriteEntry(Stream stream, int id, string name)
    {
        WriteWord(stream, id);
        WriteWord(stream, 0);
        WriteWord(stream, 1);
        var bytes = Encoding.ASCII.GetBytes(name);
        stream.WriteByte((byte)bytes.Length);
        stream.Write(bytes);
    }

    /// <summary>Encodes a big-endian fixture word independently of the production parser.</summary>
    /// <param name="stream">The owned writable stream.</param>
    /// <param name="value">The directory value to serialize.</param>
    private static void WriteWord(Stream stream, int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        stream.Write(bytes);
    }
}
