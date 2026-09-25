using System.Buffers.Binary;
using AweMultitool.Core.Install;

namespace AweMultitool.Tests.Core.Install;

/// <summary>Owns synthetic installation bytes and supplied DLLs outside every real game directory.</summary>
internal sealed class GameSetupFixture : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("awt-game-setup-").FullName;

    /// <summary>Creates an empty synthetic installation separate from its supplied inputs.</summary>
    internal GameSetupFixture() => Directory.CreateDirectory(GameDirectory);

    /// <summary>Gets the installation root modified only by the tested operation.</summary>
    internal string GameDirectory => Path.Combine(_root, "game");

    /// <summary>Gets the synthetic executable path.</summary>
    internal string Executable => Path.Combine(GameDirectory, "Neutron.exe");

    /// <summary>Writes an unknown synthetic build with the verified patch prologue, requiring explicit force.</summary>
    /// <param name="cancellationToken">Cancels fixture creation.</param>
    /// <returns>The exact original bytes for backup and restore comparisons.</returns>
    internal async Task<byte[]> CreateExecutableAsync(CancellationToken cancellationToken)
    {
        var bytes = new byte[checked((int)CdCheckPatch.ExpectedLength)];
        CdCheckPatch.OriginalCode.CopyTo(bytes.AsSpan(checked((int)CdCheckPatch.Targets[0].Offset)));
        await File.WriteAllBytesAsync(Executable, bytes, cancellationToken);
        return bytes;
    }

    /// <summary>Creates only the PE header fields consumed by the existing architecture check.</summary>
    /// <param name="name">A caller-selected fixture basename.</param>
    /// <param name="machine">The authored COFF machine word.</param>
    /// <param name="cancellationToken">Cancels fixture publication.</param>
    /// <returns>The supplied input path outside the installation.</returns>
    internal async Task<string> CreateDllAsync(string name, ushort machine, CancellationToken cancellationToken)
    {
        var bytes = new byte[256];
        bytes[0] = (byte)'M'; bytes[1] = (byte)'Z';
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x3c), 0x80);
        bytes[0x80] = (byte)'P'; bytes[0x81] = (byte)'E';
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(0x84), machine);
        var path = Path.Combine(_root, name);
        await File.WriteAllBytesAsync(path, bytes, cancellationToken);
        return path;
    }

    /// <summary>Removes only this fixture's verified temporary subtree after all operation handles retire.</summary>
    public void Dispose() => RemoveOwnedDirectory();

    /// <summary>Verifies containment before removing the fixture-owned temporary directory.</summary>
    /// <exception cref="InvalidOperationException">The resolved target is outside the expected temporary namespace.</exception>
    private void RemoveOwnedDirectory()
    {
        var expectedParent = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!Path.GetFullPath(_root).StartsWith(expectedParent, StringComparison.OrdinalIgnoreCase) ||
            !Path.GetFileName(_root).StartsWith("awt-game-setup-", StringComparison.Ordinal))
            throw new InvalidOperationException("Synthetic game setup root escaped its temporary parent.");
        Directory.Delete(_root, recursive: true);
    }
}
