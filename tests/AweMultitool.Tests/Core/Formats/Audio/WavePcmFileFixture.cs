namespace AweMultitool.Tests.Core.Formats.Audio;

/// <summary>Owns one small prepared WAVE file whose exact path can be reopened, replaced and released in adapter tests.</summary>
internal sealed class WavePcmFileFixture : IDisposable
{
    /// <summary>Writes only the supplied fixture bytes to a unique file in the platform temporary directory.</summary>
    /// <param name="payload">The complete, small test-owned WAVE or deliberately malformed payload.</param>
    /// <exception cref="IOException">The temporary file cannot be written.</exception>
    internal WavePcmFileFixture(byte[] payload)
    {
        PreparedPath = Path.Combine(Path.GetTempPath(), $"AweMultitool.WavePcmSource.{Guid.NewGuid():N}.wav");
        File.WriteAllBytes(PreparedPath, payload);
    }

    /// <summary>The test-owned absolute file path, retained even when a test removes or replaces its bytes.</summary>
    internal string PreparedPath { get; }

    /// <summary>Deletes only this fixture's file after its decoder owners have been disposed.</summary>
    /// <exception cref="IOException">The fixture remains locked or cannot be removed.</exception>
    public void Dispose() => File.Delete(PreparedPath);
}
