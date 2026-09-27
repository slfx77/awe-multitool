using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Owns a prepared-input fixture whose unwritten large logical extent uses sparse file allocation.</summary>
internal sealed class ArchivePreviewFileFixture : IDisposable
{
    /// <summary>Writes a small prefix and optionally extends the file without writing a payload-sized zero buffer.</summary>
    /// <param name="prefix">The only physically authored bytes.</param>
    /// <param name="length">The logical file length, at least the prefix length; null uses the prefix alone.</param>
    /// <exception cref="ArgumentOutOfRangeException">The logical extent is smaller than the supplied prefix.</exception>
    /// <exception cref="Win32Exception">The Windows filesystem cannot mark the extended fixture sparse.</exception>
    internal ArchivePreviewFileFixture(byte[] prefix, long? length = null)
    {
        var extent = length ?? prefix.LongLength;
        ArgumentOutOfRangeException.ThrowIfLessThan(extent, prefix.LongLength);
        PreparedPath = Path.Combine(Path.GetTempPath(), $"AweMultitool.ArchivePreview.{Guid.NewGuid():N}.bin");
        try
        {
            using var output = new FileStream(PreparedPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            if (extent > prefix.Length && OperatingSystem.IsWindows() &&
                !DeviceIoControl(output.SafeFileHandle, 0x000900C4, 0, 0, 0, 0, out _, 0))
                throw new Win32Exception(Marshal.GetLastPInvokeError(), "The preview fixture requires sparse file allocation.");
            output.Write(prefix);
            output.SetLength(extent);
        }
        catch
        {
            File.Delete(PreparedPath);
            throw;
        }
    }

    /// <summary>Gets the exact test-owned path; the operation borrows and must not delete or retain it.</summary>
    internal string PreparedPath { get; }

    /// <summary>Deletes only this fixture's unique file after every borrowed reader has closed.</summary>
    public void Dispose() => File.Delete(PreparedPath);

    /// <summary>Marks the Windows fixture sparse before extending it so unused logical bytes do not allocate a complete payload.</summary>
    /// <param name="handle">The writable test-owned file handle.</param>
    /// <param name="controlCode">The FSCTL_SET_SPARSE control code.</param>
    /// <param name="input">Null because setting sparse needs no input buffer.</param>
    /// <param name="inputSize">Zero input bytes.</param>
    /// <param name="output">Null because no output buffer is requested.</param>
    /// <param name="outputSize">Zero output bytes.</param>
    /// <param name="returned">The native returned-byte count.</param>
    /// <param name="overlapped">Null for the synchronous call.</param>
    /// <returns>Whether the filesystem accepted sparse allocation.</returns>
    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [SuppressMessage("Interoperability", "SYSLIB1054", Justification = "This portable test project does not enable unsafe code required by LibraryImport generation; the single fixed sparse-file call uses the existing test-suite interop convention.")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint controlCode,
        nint input, uint inputSize, nint output, uint outputSize, out uint returned, nint overlapped);
}
