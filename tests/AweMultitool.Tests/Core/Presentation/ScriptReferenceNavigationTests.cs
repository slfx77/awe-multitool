using System.Buffers.Binary;
using System.Text;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Script;
using AweMultitool.Core.Presentation.Scripts;

namespace AweMultitool.Tests.Core.Presentation;

/// <summary>Checks exact script return locations independently of ordinary list selection.</summary>
public sealed class ScriptReferenceNavigationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(),
        "AweMultitool.ScriptNavigation." + Guid.NewGuid().ToString("N"));
    private readonly object _sourceIdentity = new();
    private readonly GamScriptCatalog _catalog;
    private readonly GamScriptLevel _level;
    private readonly ScriptTable _table;
    private readonly ScriptsPresentation _presentation;

    /// <summary>Loads six original GAM occurrences, including duplicate tags, self links and a two-row cycle.</summary>
    public ScriptReferenceNavigationTests()
    {
        Directory.CreateDirectory(_root);
        using (var stream = File.Create(Path.Combine(_root, "level.gam")))
        {
            stream.Write("LEV1"u8);
            WriteWord(stream, 6);
            foreach (var (tag, next) in (ReadOnlySpan<(string Tag, string Next)>)
                     [("same", "same"), ("same", "same"), ("c", "d"), ("d", "c"), ("e", "f"), ("f", "e")])
            {
                stream.Write("ZZZZ"u8);
                WriteWord(stream, 2);
                WriteProperty(stream, "ObjectTag", tag);
                WriteProperty(stream, "Next", next);
                WriteWord(stream, 0);
            }
        }
        _catalog = GamScriptCatalog.Load(_root, TestContext.Current.CancellationToken);
        Assert.Empty(_catalog.Failures);
        _level = Assert.Single(_catalog.Levels);
        _table = new ScriptTable
        {
            Name = "same.sbt",
            Kind = ScriptTableKind.Script,
            BytesConsumed = 0,
            Lines = [new ScriptLine { Index = 0, Text = "same", Fields = ["same"], ByteCount = 4, EndsWithNewLine = true }]
        };
        _presentation = CreatePresentation(_sourceIdentity, 7);
    }

    /// <summary>Self references add no return entry, while equal tags, cycles and level summaries retain original occurrences.</summary>
    [Fact]
    public void SelfLinksDuplicateTagsAndCyclesKeepExactReturnLocations()
    {
        var navigation = new ScriptReferenceNavigation();
        navigation.Bind(_presentation);
        var first = _presentation.Object(_level, 0);
        var duplicate = _presentation.Object(_level, 1);
        Assert.NotEqual(first.Target, duplicate.Target);
        var self = Assert.Single(first.Links).Target!;
        Assert.Equal(first.Target, self);
        Assert.True(navigation.TryNavigateFrom(first.Target!, self, out var level, out var index));
        Assert.Same(_level, level);
        Assert.Equal(0, index);
        Assert.False(navigation.CanGoBack);
        Assert.Equal(0, navigation.HistoryCount);

        Assert.True(navigation.TryNavigateFrom(duplicate.Target!, self, out level, out index));
        Assert.Same(_level, level);
        Assert.Equal(0, index);
        AssertBack(navigation, 1);
        Assert.False(navigation.CanGoBack);

        var c = _presentation.Object(_level, 2);
        var d = _presentation.Object(_level, 3);
        Assert.Equal(d.Target, Assert.Single(c.Links).Target);
        Assert.Equal(c.Target, Assert.Single(d.Links).Target);
        Assert.True(navigation.TryNavigateFrom(c.Target!, d.Target!, out _, out _));
        Assert.True(navigation.TryNavigateFrom(d.Target!, c.Target!, out _, out _));
        Assert.True(navigation.TryNavigateFrom(c.Target!, c.Target!, out _, out _));
        Assert.Equal(2, navigation.HistoryCount);
        AssertBack(navigation, 3);
        AssertBack(navigation, 2);

        var summary = _presentation.Level(_level).Target!;
        Assert.True(navigation.TryNavigateFrom(summary, c.Target!, out _, out _));
        AssertBack(navigation, -1);
        Assert.True(navigation.TryNavigateFrom(c.Target!, summary, out level, out index));
        Assert.Same(_level, level);
        Assert.Equal(-1, index);
        AssertBack(navigation, 2);
        Assert.False(navigation.TryBack(out level, out index));
        Assert.Null(level);
        Assert.Equal(-1, index);
    }

    /// <summary>A manually selected row becomes the next return location only when the user activates another reference.</summary>
    [Fact]
    public void ManualSelectionDoesNotAddThePreviouslyDisplayedDestination()
    {
        var navigation = new ScriptReferenceNavigation();
        navigation.Bind(_presentation);
        Assert.True(navigation.TryNavigateFrom(_presentation.LevelTarget(_level, 0),
            _presentation.LevelTarget(_level, 1), out _, out _));

        // The host manually selects E; no navigation command is issued for that list selection.
        Assert.Equal(1, navigation.HistoryCount);
        Assert.True(navigation.TryNavigateFrom(_presentation.LevelTarget(_level, 4),
            _presentation.LevelTarget(_level, 5), out var level, out var index));
        Assert.Same(_level, level);
        Assert.Equal(5, index);
        navigation.Bind(_presentation);
        Assert.Equal(2, navigation.HistoryCount);
        AssertBack(navigation, 4);
        AssertBack(navigation, 0);
        Assert.False(navigation.CanGoBack);
        Assert.Equal(0, navigation.HistoryCount);
        Assert.False(navigation.TryBack(out _, out _));

        // Returning manually to A before another jump records that separate departure from A too.
        Assert.True(navigation.TryNavigateFrom(_presentation.LevelTarget(_level, 0),
            _presentation.LevelTarget(_level, 1), out _, out _));
        Assert.True(navigation.TryNavigateFrom(_presentation.LevelTarget(_level, 0),
            _presentation.LevelTarget(_level, 2), out _, out _));
        Assert.Equal(2, navigation.HistoryCount);
        AssertBack(navigation, 0);
        Assert.True(navigation.CanGoBack);
        Assert.Equal(1, navigation.HistoryCount);
        AssertBack(navigation, 0);
        Assert.False(navigation.CanGoBack);
        Assert.Equal(0, navigation.HistoryCount);
        Assert.False(navigation.TryBack(out _, out _));
    }

    /// <summary>Both ends must belong to the exact current level mapping; table, stale and foreign targets leave Back intact.</summary>
    [Fact]
    public void UnsupportedAndForeignTargetsCannotChangePendingHistory()
    {
        var navigation = new ScriptReferenceNavigation();
        var current = _presentation.LevelTarget(_level, 0);
        var destination = _presentation.LevelTarget(_level, 1);
        Assert.False(navigation.TryNavigateFrom(current, destination, out _, out _));
        navigation.Bind(_presentation);
        Assert.True(navigation.TryNavigateFrom(current, destination, out _, out _));
        var wrongMapping = CreatePresentation(_sourceIdentity, 7);
        var stale = CreatePresentation(_sourceIdentity, 6);
        var foreign = CreatePresentation(new object(), 7);
        foreach (var rejected in new[]
                 {
                     wrongMapping.LevelTarget(_level, 0), stale.LevelTarget(_level, 0),
                     foreign.LevelTarget(_level, 0), _presentation.Table(_table).Target!,
                     _presentation.Line(_table, _table.Lines[0]).Target!
                 })
        {
            Assert.False(navigation.TryNavigateFrom(current, rejected, out _, out _));
            Assert.False(navigation.TryNavigateFrom(rejected, destination, out _, out _));
            Assert.True(navigation.CanGoBack);
            Assert.Equal(1, navigation.HistoryCount);
        }
        AssertBack(navigation, 0);
        Assert.False(navigation.CanGoBack);
    }

    /// <summary>Rebinding the same presentation retains history; a new mapping or retired source releases every return location.</summary>
    [Fact]
    public void ReplacementAndRetirementCannotResurrectOldReturnLocations()
    {
        var navigation = new ScriptReferenceNavigation();
        navigation.Bind(_presentation);
        Assert.True(navigation.TryNavigateFrom(_presentation.LevelTarget(_level, 0),
            _presentation.LevelTarget(_level, 1), out _, out _));
        navigation.Bind(_presentation);
        Assert.Equal(1, navigation.HistoryCount);

        var replacement = CreatePresentation(_sourceIdentity, 7);
        navigation.Bind(replacement);
        Assert.False(navigation.CanGoBack);
        Assert.Equal(0, navigation.HistoryCount);
        Assert.False(navigation.TryNavigateFrom(_presentation.LevelTarget(_level, 0),
            replacement.LevelTarget(_level, 1), out _, out _));
        Assert.True(navigation.TryNavigateFrom(replacement.LevelTarget(_level, 4),
            replacement.LevelTarget(_level, 5), out _, out _));
        navigation.Bind(null);
        Assert.False(navigation.CanGoBack);
        Assert.False(navigation.TryBack(out _, out _));
        Assert.False(navigation.TryNavigateFrom(replacement.LevelTarget(_level, 4),
            replacement.LevelTarget(_level, 5), out _, out _));
        navigation.Bind(replacement);
        Assert.Equal(0, navigation.HistoryCount);
        Assert.False(navigation.TryBack(out _, out _));
    }

    /// <summary>Repeated original occurrences remain ordered while only the oldest excess return locations are discarded.</summary>
    [Fact]
    public void ReferenceChainRetainsExactlyTheNewest256ReturnLocations()
    {
        const int jumps = 260;
        const int retained = 256;
        Assert.Equal(retained, ScriptReferenceNavigation.MaximumHistory);
        var navigation = new ScriptReferenceNavigation();
        navigation.Bind(_presentation);
        for (var jump = 0; jump < jumps; jump++)
        {
            Assert.True(navigation.TryNavigateFrom(_presentation.LevelTarget(_level, jump % 6),
                _presentation.LevelTarget(_level, (jump + 1) % 6), out var level, out var index));
            Assert.Same(_level, level);
            Assert.Equal((jump + 1) % 6, index);
            Assert.Equal(Math.Min(jump + 1, retained), navigation.HistoryCount);
        }
        for (var jump = jumps - 1; jump >= jumps - retained; jump--)
        {
            AssertBack(navigation, jump % 6);
            Assert.Equal(jump - (jumps - retained), navigation.HistoryCount);
        }
        Assert.False(navigation.CanGoBack);
        Assert.False(navigation.TryBack(out _, out _));
    }

    /// <summary>Creates another exact mapping over the same original files, with independently chosen source identity and generation.</summary>
    private ScriptsPresentation CreatePresentation(object sourceIdentity, long generation) =>
        new(_catalog, [new(Path.Combine(_root, "same.sbt"), "same", _table)], sourceIdentity, generation);

    /// <summary>Checks that Back resolves the original level object and authored occurrence before consuming it.</summary>
    private void AssertBack(ScriptReferenceNavigation navigation, int expectedIndex)
    {
        Assert.True(navigation.TryBack(out var level, out var index));
        Assert.Same(_level, level);
        Assert.Equal(expectedIndex, index);
    }

    /// <summary>Writes one real GAM text property using the existing fixture wire format.</summary>
    private static void WriteProperty(Stream stream, string name, string value)
    {
        var nameBytes = Encoding.Latin1.GetBytes(name);
        var valueBytes = Encoding.Latin1.GetBytes(value);
        stream.WriteByte((byte)nameBytes.Length);
        stream.Write(nameBytes);
        WriteWord(stream, (uint)GamValueKind.Text);
        WriteWord(stream, (uint)valueBytes.Length);
        stream.WriteByte((byte)valueBytes.Length);
        stream.Write(valueBytes);
    }

    /// <summary>Writes one big-endian source field without introducing another GAM parser.</summary>
    private static void WriteWord(Stream stream, uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        stream.Write(bytes);
    }

    /// <summary>Removes only this test instance's authored temporary GAM source.</summary>
    public void Dispose() => Directory.Delete(_root, recursive: true);
}
