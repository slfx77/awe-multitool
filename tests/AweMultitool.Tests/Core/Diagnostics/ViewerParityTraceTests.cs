using System.Text.Json;
using AweMultitool.Core.Diagnostics;

namespace AweMultitool.Tests.Core.Diagnostics;

/// <summary>Verifies evidence preservation, bounded overload accounting, and explicit unassessed visual results.</summary>
public sealed class ViewerParityTraceTests
{
    /// <summary>Runtime observations cannot replace prior evidence and never automatically assert visual success.</summary>
    [Fact]
    public async Task ReportIsFreshAndDoesNotClaimParity()
    {
        var directory = Directory.CreateTempSubdirectory("awt-native-trace-").FullName;
        try
        {
            var path = Path.Combine(directory, "report.jsonl");
            await using var trace = new ViewerParityTrace(path);
            trace.Record("observed", new { admitted = true });
            await trace.DisposeAsync();
            var before = File.ReadAllBytes(path);
            Assert.Throws<IOException>(() => new ViewerParityTrace(path));
            Assert.Equal(before, File.ReadAllBytes(path));
            var rows = File.ReadAllLines(path).Select(static line => JsonDocument.Parse(line).RootElement.Clone()).ToArray();
            Assert.Equal(2, rows.Length);
            Assert.Equal("not-assessed", rows[1].GetProperty("visualParity").GetString());
            Assert.Equal("not-integrated", rows[1].GetProperty("nativeReadback").GetString());
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    /// <summary>A full producer queue loses only counted observations; the report cannot imply complete evidence after overload.</summary>
    [Fact]
    public async Task BoundedQueueAccountsForEveryOfferedObservation()
    {
        var directory = Directory.CreateTempSubdirectory("awt-native-overload-").FullName;
        try
        {
            var path = Path.Combine(directory, "report.jsonl");
            await using var trace = new ViewerParityTrace(path);
            for (var index = 0; index < 4096; index++) trace.Record("offered", new { index });
            await trace.DisposeAsync();
            var rows = File.ReadAllLines(path).Select(static line => JsonDocument.Parse(line).RootElement.Clone()).ToArray();
            var dropped = rows[^1].GetProperty("droppedEvents").GetInt64();
            Assert.Equal(4096L, rows.LongLength - 1 + dropped);
            Assert.All(rows[..^1], static row => Assert.Equal("offered", row.GetProperty("kind").GetString()));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
