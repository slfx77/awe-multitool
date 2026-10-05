using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Models.Export;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Reads actual native model files published by the same operation as the GUI export commands.</summary>
internal static class Gr2NativeAppearanceExport
{
    /// <summary>Exports a retained source and reads its committed file without substituting browser geometry.</summary>
    /// <param name="prepared">The source-independent preparation whose original input buffers may already be cleared.</param>
    /// <returns>The exact published GLB bytes and triangle count after checking terminal fidelity.</returns>
    internal static async Task<(byte[] Glb, int Triangles)> ReadAsync(ModelPreviewPreparation prepared)
    {
        var token = TestContext.Current.CancellationToken;
        var root = Path.Combine(Path.GetTempPath(), $"awe-native-appearance-{Guid.NewGuid():N}");
        try
        {
            var result = await new ModelExportOperation().ExecuteAsync(new ModelExportRequest(prepared, root, "model"), token);
            var written = Assert.IsType<ModelWriteResult>(result.WriteResult);
            Assert.Equal(ModelItemOutcome.Converted, written.Outcome);
            Assert.Equal(written.OutputPath, result.OutputPath);
            Assert.Equal(0, written.Fidelity.PendingCount);
            foreach (var row in written.Fidelity.Rows)
            {
                if (row.Outcome == ModelFidelityOutcome.Approximated)
                    Assert.True(Assert.IsType<ModelFidelityBounds>(row.Bounds).IsWithinLimit);
            }
            var bytes = await File.ReadAllBytesAsync(Assert.IsType<string>(result.OutputPath), token);
            Assert.Equal(bytes.LongLength, written.BytesWritten);
            Assert.Single(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
            return (bytes, result.Triangles);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
