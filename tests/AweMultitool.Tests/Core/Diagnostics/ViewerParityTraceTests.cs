using System.Numerics;
using System.Text.Json;
using AweMultitool.Core.Diagnostics;

namespace AweMultitool.Tests.Core.Diagnostics;

/// <summary>Verifies evidence preservation, bounded overload accounting, and explicit unassessed visual results.</summary>
public sealed class ViewerParityTraceTests
{
    /// <summary>Explicit trace metadata preserves anonymous payloads, public numeric fields and exact closure JSON with reflection defaults disabled.</summary>
    [Fact]
    public async Task DynamicPayloadFieldsAndSummaryRetainTheirExactShape()
    {
        var directory = Directory.CreateTempSubdirectory("awt-native-trace-shape-").FullName;
        try
        {
            var path = Path.Combine(directory, "report.jsonl");
            await using var trace = new ViewerParityTrace(path);
            trace.Record("dynamic", new { offset = new Vector3(1, 2, 3), optional = (string?)null });
            await trace.DisposeAsync();
            var lines = await File.ReadAllLinesAsync(path, TestContext.Current.CancellationToken);
            Assert.Equal(2, lines.Length);
            Assert.Equal("""{"sequence":1,"kind":"dynamic","data":{"offset":{"X":1,"Y":2,"Z":3},"optional":null}}""", lines[0]);
            Assert.Equal("""{"kind":"trace-closed","droppedEvents":0,"visualParity":"not-assessed","nativeReadback":"not-integrated"}""", lines[1]);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    /// <summary>A paused scene's final observation is readable before the report owner shuts down.</summary>
    [Fact]
    public async Task IdleReportFlushesBeforeDisposal()
    {
        var directory = Directory.CreateTempSubdirectory("awt-native-live-trace-").FullName;
        try
        {
            var path = Path.Combine(directory, "report.jsonl");
            await using var trace = new ViewerParityTrace(path);
            trace.Record("native-state", new { state = "Presented", wireframe = true });
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            string content;
            do
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(stream);
                content = await reader.ReadToEndAsync(timeout.Token);
                if (!content.EndsWith('\n')) await Task.Delay(20, timeout.Token);
            } while (!content.EndsWith('\n'));

            var row = JsonDocument.Parse(content).RootElement.Clone();
            Assert.Equal("native-state", row.GetProperty("kind").GetString());
            Assert.Equal("Presented", row.GetProperty("data").GetProperty("state").GetString());
            Assert.True(row.GetProperty("data").GetProperty("wireframe").GetBoolean());
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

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
            var before = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
            Assert.Throws<IOException>(() => new ViewerParityTrace(path));
            Assert.Equal(before, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
            var lines = await File.ReadAllLinesAsync(path, TestContext.Current.CancellationToken);
            var rows = lines.Select(static line => JsonDocument.Parse(line).RootElement.Clone()).ToArray();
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
            var lines = await File.ReadAllLinesAsync(path, TestContext.Current.CancellationToken);
            var rows = lines.Select(static line => JsonDocument.Parse(line).RootElement.Clone()).ToArray();
            var dropped = rows[^1].GetProperty("droppedEvents").GetInt64();
            Assert.Equal(4096L, rows.LongLength - 1 + dropped);
            Assert.All(rows[..^1], static row => Assert.Equal("offered", row.GetProperty("kind").GetString()));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
