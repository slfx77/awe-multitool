// SPDX-License-Identifier: 0BSD
using System.Runtime.ExceptionServices;
using Slfx77.Multitool.Core.Playback;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Adapts a borrowed sequential OMT cursor to bounded random access for directory and model readers.</summary>
internal static class OmtSourceAccess
{
    /// <summary>Runs a reader directly or through one temporary file, releasing preparation before returning.</summary>
    /// <param name="input">A borrowed cursor that remains open for its caller.</param>
    /// <param name="length">The captured decoded extent required for a sequential cursor.</param>
    /// <param name="read">The synchronous random-access reader; it must not retain the supplied cursor.</param>
    /// <param name="cancellationToken">Cancels bounded preparation and subsequent parsing.</param>
    /// <returns>The reader's result, whose identities must describe the original source.</returns>
    /// <exception cref="NotSupportedException">A sequential input has no known extent.</exception>
    /// <exception cref="InvalidDataException">The sequential extent is outside the OMT offset domain.</exception>
    /// <exception cref="AggregateException">Reading and temporary-resource retirement both fail.</exception>
    internal static T Read<T>(Stream input, long? length, Func<Stream, T> read, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (input.CanSeek) return read(input);
        if (length is not { } size)
            throw new NotSupportedException("Nonseekable OMT input requires a known source length for bounded file preparation.");
        if (size > int.MaxValue)
            throw new InvalidDataException("OMT offsets exceed the supported signed 32-bit range.");
        if (size < 8) throw new InvalidDataException($"OMT file is {size} bytes, too short to hold a header.");
        PreparedMediaFile? prepared = null;
        FileStream? staged = null;
        T? result = default;
        Exception? failure = null;
        try
        {
            prepared = PreparedMediaFile.CreateAsync(input, ".omt", size,
                cancellationToken: cancellationToken).GetAwaiter().GetResult();
            cancellationToken.ThrowIfCancellationRequested();
            staged = new FileStream(prepared.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                65536, FileOptions.RandomAccess);
            result = read(staged);
        }
        catch (Exception readFailure) { failure = readFailure; }
        try { staged?.Dispose(); }
        catch (Exception streamFailure) { failure = failure is null ? streamFailure : new AggregateException(failure, streamFailure); }
        try { prepared?.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
        catch (Exception fileFailure) { failure = failure is null ? fileFailure : new AggregateException(failure, fileFailure); }
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
        return result!;
    }
}
