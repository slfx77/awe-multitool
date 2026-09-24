using System.Text;
using AweMultitool.Core.BinaryIO;

namespace AweMultitool.Core.Formats.Level;

/// <summary>
///     Reader for AWE Games' <c>.gam</c> entity files — the layer that places objects in a level.
/// </summary>
/// <remarks>
///     <para>Specification and evidence trail: <c>docs/formats/awe-game-formats.md</c>.</para>
///     <para>
///         Big-endian, like the OMT containers it sits beside, but this is AWE's own format rather than
///         anything in Open Media Toolkit. The four-character magic is the level's own id (<c>LEV1</c>,
///         <c>LV3B</c>, <c>VR07</c>) rather than a constant, so there is nothing to validate it against
///         beyond the structure parsing cleanly to the end of the file.
///     </para>
/// </remarks>
public static class GamFile
{
    /// <summary>
    ///     An object with more properties than this is taken as evidence of a desynchronized stream.
    ///     The largest real object in the game has 60.
    /// </summary>
    private const int MaxPlausibleProperties = 1024;

    /// <summary>Maximum admitted input extent, bounding retained property payloads to 64 MiB.</summary>
    public const int MaximumInputBytes = 64 * 1024 * 1024;

    /// <summary>Maximum object rows admitted before allocating the object table.</summary>
    public const int MaximumObjects = 65_536;

    /// <summary>Maximum aggregate property rows, independent of the byte and per-object limits.</summary>
    public const int MaximumProperties = 1_048_576;

    /// <summary>Parses a borrowed byte span and returns independently owned entity data.</summary>
    /// <param name="data">The complete input extent, including any trailing bytes.</param>
    /// <param name="name">A diagnostic label; it does not affect format interpretation.</param>
    /// <returns>The parsed entities and consumed byte count; checksum mismatches remain inspectable.</returns>
    /// <exception cref="InvalidDataException">The structure is malformed or exceeds an admission limit.</exception>
    public static GamLevel Parse(ReadOnlySpan<byte> data, string name = "level")
        => Parse(data, name, CancellationToken.None);

    /// <summary>Parses a borrowed span with cancellation between bounded format reads.</summary>
    /// <param name="data">The complete input extent, never copied as a whole.</param>
    /// <param name="name">The original input label used in diagnostics.</param>
    /// <param name="cancellationToken">Cancels reads and prevents publishing an incomplete result.</param>
    /// <returns>Owned entity data with the original raw property bytes.</returns>
    /// <exception cref="InvalidDataException">The input is malformed or exceeds an admission limit.</exception>
    /// <exception cref="OperationCanceledException">Parsing is canceled.</exception>
    public static GamLevel Parse(ReadOnlySpan<byte> data, string name, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        AdmitLength(data.Length, name);
        var input = new GamSpanInput(data, name, cancellationToken);
        var result = ParseCore(ref input, name);
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>Parses a declared input window from a borrowed stream at its current position.</summary>
    /// <param name="source">Readable caller-owned stream; seeking is not required.</param>
    /// <param name="length">Available bytes from the current position, capped at MaximumInputBytes.</param>
    /// <param name="name">The original input label used in diagnostics.</param>
    /// <param name="cancellationToken">Cancels before and after each read of at most 16 KiB.</param>
    /// <returns>Owned entities and consumed bytes relative to the window's beginning.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The length is negative.</exception>
    /// <exception cref="InvalidDataException">The structure is invalid, truncated or exceeds a limit.</exception>
    /// <exception cref="IOException">The source fails while reading.</exception>
    /// <exception cref="OperationCanceledException">Parsing is canceled.</exception>
    /// <remarks>Leaves trailing bytes unread and the stream open on every exit. Cancellation cannot
    /// interrupt a synchronous read already blocked inside the caller's stream implementation.</remarks>
    public static GamLevel Parse(Stream source, long length, string name = "level",
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        AdmitLength(length, name);
        var input = new GamStreamInput(source, (int)length, name, cancellationToken);
        var result = ParseCore(ref input, name);
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>Opens one GAM file for bounded sequential parsing and closes it before returning.</summary>
    /// <param name="path">The input file, opened for shared reads only.</param>
    /// <param name="name">An optional diagnostic label, defaulting to the file name.</param>
    /// <param name="cancellationToken">Cancels before opening and during parsing.</param>
    /// <returns>Entities that do not retain the input handle or a whole-file buffer.</returns>
    /// <exception cref="InvalidDataException">The file is malformed or exceeds an admission limit.</exception>
    /// <exception cref="IOException">Opening or reading the file fails.</exception>
    /// <exception cref="UnauthorizedAccessException">The file is not readable by the current user.</exception>
    /// <exception cref="OperationCanceledException">Parsing is canceled.</exception>
    public static GamLevel ParseFile(string path, string? name = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        cancellationToken.ThrowIfCancellationRequested();
        using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            16 * 1024, FileOptions.SequentialScan);
        return Parse(source, source.Length, name ?? Path.GetFileName(path), cancellationToken);
    }

    /// <summary>Checks declared input size before any object or property allocation.</summary>
    /// <param name="length">The complete nonnegative window extent.</param>
    /// <param name="name">The label used when reporting an excessive extent.</param>
    /// <exception cref="ArgumentOutOfRangeException">The length is negative.</exception>
    /// <exception cref="InvalidDataException">The byte admission limit is exceeded.</exception>
    private static void AdmitLength(long length, string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        if (length > MaximumInputBytes)
        {
            throw new InvalidDataException(
                $"'{name}': {length} bytes exceeds the .gam input limit of {MaximumInputBytes} bytes.");
        }
    }

    /// <summary>Interprets the GAM structure once for either span or sequential stream storage.</summary>
    /// <typeparam name="T">The bounded, cancellable input implementation, never boxed.</typeparam>
    /// <param name="input">The advancing borrowed input window.</param>
    /// <param name="name">The original diagnostic label.</param>
    /// <returns>A complete model; trailing bytes are not consumed.</returns>
    /// <exception cref="InvalidDataException">Structure or allocation admission fails.</exception>
    private static GamLevel ParseCore<T>(ref T input, string name) where T : IGamInput, allows ref struct
    {
        if (input.Length < 8)
            throw new InvalidDataException($"'{name}': {input.Length} bytes is too short to hold a .gam header.");

        Span<byte> header = stackalloc byte[8];
        input.Read(header, ".gam header");
        var levelId = BigEndian.Tag(header, 0);
        var objectCount = (int)BigEndian.U32(header, 4);

        if (objectCount < 0 || (long)objectCount * 12 > input.Length)
        {
            throw new InvalidDataException(
                $"'{name}': declares {objectCount} objects, which cannot fit in {input.Length} bytes.");
        }
        if (objectCount > MaximumObjects)
            throw new InvalidDataException(
                $"'{name}': {objectCount} objects exceeds the .gam object limit of {MaximumObjects}.");

        var objects = new GamObject[objectCount];
        var totalProperties = 0;
        for (var i = 0; i < objectCount; i++)
        {
            objects[i] = ReadObject(ref input, name, i, ref totalProperties);
        }

        return new GamLevel { LevelId = levelId, Objects = objects, BytesConsumed = input.Position };
    }

    /// <summary>Reads one admitted object and compares its stored checksum without rejecting mismatches.</summary>
    /// <typeparam name="T">The bounded input implementation.</typeparam>
    /// <param name="input">The advancing window.</param>
    /// <param name="name">The original diagnostic label.</param>
    /// <param name="index">The object's original ordinal.</param>
    /// <param name="totalProperties">Aggregate admitted property rows, updated before table allocation.</param>
    /// <returns>An object retaining every declared property and the original checksum.</returns>
    private static GamObject ReadObject<T>(ref T input, string name, int index, ref int totalProperties)
        where T : IGamInput, allows ref struct
    {
        Span<byte> header = stackalloc byte[8];
        input.Read(header, $"object {index} header");
        var classCode = BigEndian.Tag(header, 0);
        var propertyCount = (int)BigEndian.U32(header, 4);

        if (propertyCount is < 0 or > MaxPlausibleProperties)
        {
            throw new InvalidDataException(
                $"'{name}': object {index} ('{classCode}') declares {propertyCount} properties, " +
                "which means the stream has desynchronised.");
        }

        if (propertyCount > MaximumProperties - totalProperties)
            throw new InvalidDataException(
                $"'{name}': object {index} exceeds the .gam aggregate property limit of {MaximumProperties}.");
        totalProperties += propertyCount;
        var properties = new GamProperty[propertyCount];
        uint sum = 0;
        for (var i = 0; i < propertyCount; i++)
        {
            properties[i] = ReadProperty(ref input, name, index, i);
            sum = unchecked(sum + Contribution(properties[i]));
        }

        input.Read(header[..4], $"object {index} checksum");
        var checksum = BigEndian.U32(header, 0);

        return new GamObject(classCode, properties, checksum, checksum == sum);
    }

    /// <summary>
    ///     What one property adds to the object checksum: its raw big-endian value word for the four
    ///     dword-valued types, nothing for text and the two payload-free types — mirroring the
    ///     engine's accumulator adds at <c>0x473c4f</c>–<c>0x473cb2</c>.
    /// </summary>
    private static uint Contribution(GamProperty property)
    {
        return property.Kind is GamValueKind.Flags or GamValueKind.Real
            or GamValueKind.Enumeration or GamValueKind.Word && property.Raw.Length >= 4
            ? BigEndian.U32(property.Raw, 0)
            : 0;
    }

    /// <summary>Reads a Latin1-named property and owns its raw value, preserving extra declared bytes.</summary>
    /// <typeparam name="T">The bounded input implementation.</typeparam>
    /// <param name="input">The advancing input window.</param>
    /// <param name="name">The original diagnostic label.</param>
    /// <param name="objectIndex">The owning object's ordinal.</param>
    /// <param name="propertyIndex">The property's ordinal within that object.</param>
    /// <returns>A property with original kind, payload and decoded text where applicable.</returns>
    /// <exception cref="InvalidDataException">A declared range, kind or paired text length is invalid.</exception>
    private static GamProperty ReadProperty<T>(
        ref T input, string name, int objectIndex, int propertyIndex) where T : IGamInput, allows ref struct
    {
        Span<byte> header = stackalloc byte[8];
        input.Read(header[..1], $"object {objectIndex} property {propertyIndex} name length");
        int nameLength = header[0];

        Span<byte> nameBytes = stackalloc byte[255];
        input.Read(nameBytes[..nameLength], $"object {objectIndex} property {propertyIndex} name");
        var propertyName = Encoding.Latin1.GetString(nameBytes[..nameLength]);

        input.Read(header, $"property '{propertyName}' header");
        var kind = (GamValueKind)BigEndian.U32(header, 0);
        var size = (int)BigEndian.U32(header, 4);

        if (size < 0)
        {
            throw new InvalidDataException($"'{name}': property '{propertyName}' declares a negative size.");
        }

        // The enum is the engine's complete space — its jump tables accept exactly 0-6 and its own
        // default path desynchronizes — so a code outside it is corruption, not a gap to skip.
        if (!Enum.IsDefined(kind))
        {
            throw new InvalidDataException(
                $"'{name}': property '{propertyName}' uses unknown value type {(int)kind} " +
                $"({size} bytes) at offset {input.Position - 8}.");
        }

        if (kind == GamValueKind.Text)
        {
            // `size` counts characters; the stored value adds its own count byte in front, and the
            // two agree in every file. Trust the inner byte and validate the pair.
            input.Read(header[..1], $"property '{propertyName}' string length");
            int textLength = header[0];
            if (textLength != size)
            {
                throw new InvalidDataException(
                    $"'{name}': property '{propertyName}' declares {size} characters but stores {textLength}.");
            }

            var raw = input.ReadOwned(textLength, $"property '{propertyName}' text");
            var text = Encoding.Latin1.GetString(raw);

            return new GamProperty { Name = propertyName, Kind = kind, Raw = raw, Text = text };
        }

        var value = input.ReadOwned(size, $"property '{propertyName}' value");

        return new GamProperty { Name = propertyName, Kind = kind, Raw = value };
    }
}
