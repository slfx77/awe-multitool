using Microsoft.Win32.SafeHandles;

namespace AweMultitool.Core.Formats.Audio;

internal static class AudioPayloadReader
{
    public static byte[] ReadExactly(SafeFileHandle handle, long offset, int length)
    {
        var bytes = new byte[length];
        var totalRead = 0;
        while (totalRead < bytes.Length)
        {
            var bytesRead = RandomAccess.Read(
                handle, bytes.AsSpan(totalRead), checked(offset + totalRead));
            if (bytesRead == 0)
            {
                throw new EndOfStreamException(
                    $"Expected {bytes.Length} bytes at offset {offset}, but reached the end after {totalRead} bytes.");
            }

            totalRead += bytesRead;
        }

        return bytes;
    }
}