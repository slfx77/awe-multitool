using AweMultitool.CLI;
using Xunit;

namespace AweMultitool.Tests.CLI;

public sealed class GrannyCommandTests
{
    [Fact]
    public void DirectoryInputFindsBothGrannyGenerationsCaseInsensitively()
    {
        var root = Path.Combine(Path.GetTempPath(), $"awe-granny-command-{Guid.NewGuid():N}");
        var nested = Path.Combine(root, "nested");
        Directory.CreateDirectory(nested);

        try
        {
            var granny1 = Path.Combine(root, "first.GRN");
            var granny2 = Path.Combine(nested, "second.Gr2");
            File.WriteAllBytes(granny1, []);
            File.WriteAllBytes(granny2, []);
            File.WriteAllBytes(Path.Combine(root, "ignored.txt"), []);

            var files = GrannyCommand.Inputs(root);

            var expected = new[] { granny1, granny2 };
            Array.Sort(expected, StringComparer.OrdinalIgnoreCase);
            Assert.Equal(expected, files);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void SingleFileInputIsKeptForParserSniffing()
    {
        var input = Path.Combine("somewhere", "model.without-a-standard-extension");

        Assert.Equal([input], GrannyCommand.Inputs(input));
    }
}
