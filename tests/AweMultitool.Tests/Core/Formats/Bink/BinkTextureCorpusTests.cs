using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using AweMultitool.Core.Formats.Bink;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Tests.Helpers;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Bink;

public sealed class BinkTextureCorpusTests(TestPaths paths)
{
    private const string CorpusPayloadFingerprint =
        "5af1c0a9af7a246730944ddd5546c15fc7759a6dcdf06550b17fa08b18da515c";
    private const string AlphaPayloadSha256 =
        "bf2e4779ce9c171a60e9b4a8b800a1a00181fa82e23f383448c46e3715bd901e";
    private const string AlphaOracleRgbaSha256 =
        "8a39d2abd3999ab73c34db2476849cddf303ce389b35826850f9a700589b4a90";

    [CorpusFact]
    public void EveryUniqueGrannyBinkTextureMatchesTheShippedDecoder()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The shipped Bink runtime requires Windows.");
        Assert.SkipUnless(paths.GrannyGames.Count == 2, "The two Granny 1 games are not staged.");
        Assert.NotNull(paths.RepoRoot);

        var employee = paths.Build(AweGame.EmployeeOfTheMonth)!;
        var x86Dotnet = @"C:\Program Files (x86)\dotnet\dotnet.exe";
        var oracle = new[]
        {
            Path.Combine(paths.RepoRoot!, "tools", "oracle", "BinkOracle", "bin", "Release",
                "net10.0", "BinkOracle.dll"),
            Path.Combine(paths.RepoRoot!, "tools", "oracle", "BinkOracle", "bin", "Debug",
                "net10.0", "BinkOracle.dll"),
        }.FirstOrDefault(File.Exists);
        var runtime = employee.File("binkw32.dll");
        Assert.True(File.Exists(x86Dotnet), $"The x86 .NET host is missing: {x86Dotnet}");
        Assert.True(oracle is not null,
            "Build tools/oracle/BinkOracle before running the explicit Bink corpus gate.");
        Assert.True(runtime is not null, "Employee of the Month's binkw32.dll is missing.");

        var census = ReadCorpusVectors();
        Assert.Equal(235, census.TextureRecords);
        Assert.Equal(2, census.RawRecords);
        Assert.Equal(233, census.BinkRecords);
        Assert.Equal(231, census.Format4Records);
        Assert.Equal(2, census.Format5Records);
        Assert.Equal(166, census.Unique.Count);
        Assert.Equal(
            new[]
            {
                ((32, 32), 1),
                ((64, 64), 7),
                ((128, 128), 34),
                ((256, 256), 121),
                ((512, 512), 3),
            },
            census.Unique.Values
                .GroupBy(vector => (vector.Width, vector.Height))
                .OrderBy(group => group.Key.Width)
                .ThenBy(group => group.Key.Height)
                .Select(group => (group.Key, group.Count())));

        var fingerprintBytes = Encoding.UTF8.GetBytes(
            string.Join('\n', census.Unique.Keys.Order(StringComparer.Ordinal)));
        Assert.Equal(CorpusPayloadFingerprint, Sha256(fingerprintBytes));

        long totalDirectError = 0;
        long totalRedBlueSwapError = 0;
        long totalVerticalFlipError = 0;
        long totalRgbSamples = 0;
        var globalMaximum = 0;
        var worstImageMean = 0d;
        var worstImageContext = string.Empty;
        var alphaVectors = 0;
        var fidelityFailures = new List<string>();
        var verifiedOpaqueIntegration = false;
        var verifiedAlphaIntegration = false;

        using var session = new BinkOracleSession(x86Dotnet, oracle!, runtime!);
        foreach (var vector in census.Unique.Values.OrderBy(
                     item => item.PayloadSha256, StringComparer.Ordinal))
        {
            var managed = BinkTextureDecoder.Decode(vector.Bink);
            var expected = session.Decode(vector.Bink.Span);
            var context =
                $"{vector.Source}; payload {vector.PayloadSha256}; fmt={vector.Format}";

            Assert.True(managed.Width == vector.Width && managed.Height == vector.Height,
                $"Managed dimensions differ from 0303 for {context}: " +
                $"{managed.Width}x{managed.Height} != {vector.Width}x{vector.Height}.");
            Assert.True(expected.Width == vector.Width && expected.Height == vector.Height,
                $"Oracle dimensions differ from 0303 for {context}: " +
                $"{expected.Width}x{expected.Height} != {vector.Width}x{vector.Height}.");
            Assert.Equal(checked(vector.Width * vector.Height * 4), managed.Rgba.Length);
            Assert.Equal(managed.Rgba.Length, expected.Rgba.Length);

            var comparison = Compare(
                managed.Rgba, expected.Rgba, vector.Width, vector.Height, context);
            if (comparison.MaximumRgbDelta > 4 || comparison.MeanRgbDelta > 0.5)
            {
                fidelityFailures.Add(
                    $"{context}: maximum {comparison.MaximumRgbDelta} at " +
                    $"({comparison.MaximumX},{comparison.MaximumY}) channel " +
                    $"{comparison.MaximumChannel}, MAE {comparison.MeanRgbDelta:F6}; " +
                    $"managed/oracle SHA-256 " +
                    $"{Sha256(managed.Rgba)}/{Sha256(expected.Rgba)}. " +
                    comparison.ChannelSummary);
            }

            totalDirectError += comparison.DirectError;
            totalRedBlueSwapError += comparison.RedBlueSwapError;
            totalVerticalFlipError += comparison.VerticalFlipError;
            totalRgbSamples += checked((long)vector.Width * vector.Height * 3);
            globalMaximum = Math.Max(globalMaximum, comparison.MaximumRgbDelta);
            if (comparison.MeanRgbDelta > worstImageMean)
            {
                worstImageMean = comparison.MeanRgbDelta;
                worstImageContext = context;
            }

            if (vector.HasAlpha)
            {
                alphaVectors++;
                Assert.Equal(AlphaPayloadSha256, vector.PayloadSha256);
                Assert.Equal(AlphaOracleRgbaSha256, Sha256(expected.Rgba));
                Assert.All(Enumerable.Range(0, expected.Rgba.Length / 4),
                    pixel => Assert.Equal(0, expected.Rgba[(pixel * 4) + 3]));
            }

            if ((!vector.HasAlpha && !verifiedOpaqueIntegration) ||
                (vector.HasAlpha && !verifiedAlphaIntegration))
            {
                AssertGrannyIntegration(vector, managed);
                verifiedOpaqueIntegration |= !vector.HasAlpha;
                verifiedAlphaIntegration |= vector.HasAlpha;
            }
        }

        Assert.Equal(1, alphaVectors);
        Assert.True(verifiedOpaqueIntegration);
        Assert.True(verifiedAlphaIntegration);
        var aggregateSummary =
            $"Aggregate production MAE {totalDirectError / (double)totalRgbSamples:F9}; " +
            $"global max {globalMaximum}; worst image MAE {worstImageMean:F9} " +
            $"({worstImageContext}).";
        Assert.True(fidelityFailures.Count == 0,
            $"{fidelityFailures.Count} of {census.Unique.Count} unique BIKi streams exceeded " +
            "RGB max<=4 or MAE<=0.5:\n" +
            string.Join("\n", fidelityFailures.Take(12)) +
            (fidelityFailures.Count > 12
                ? $"\n... {fidelityFailures.Count - 12} additional failures omitted."
                : string.Empty) +
            $"\n{aggregateSummary}");
        Assert.True(totalDirectError < totalRedBlueSwapError,
            $"Direct RGB error {totalDirectError} was not below red/blue-swapped error " +
            $"{totalRedBlueSwapError}; a channel permutation may have passed.");
        Assert.True(totalDirectError < totalVerticalFlipError,
            $"Direct RGB error {totalDirectError} was not below vertically flipped error " +
            $"{totalVerticalFlipError}; an orientation error may have passed.");
    }

    [CorpusFact]
    public async Task RepresentativeDecodedPlanesMatchFfmpeg()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "This diagnostic is staged on Windows.");
        Assert.SkipUnless(paths.GrannyGames.Count == 2, "The two Granny 1 games are not staged.");
        var ffmpeg = FindFfmpeg();
        Assert.SkipUnless(ffmpeg is not null, "ffmpeg is not available on PATH.");

        var census = ReadCorpusVectors();
        var wantedNames = new[]
        {
            "fowlmummybase.grn",
            "sanjelly_model.grn",
            "ray_model.grn",
            "dude1_model.grn",
            "carbase.grn",
        };
        var vectors = wantedNames.Select(name => census.Unique.Values.First(vector =>
                vector.Source.EndsWith(name, StringComparison.OrdinalIgnoreCase)))
            .Append(census.Unique.Values.Single(vector => vector.HasAlpha))
            .ToArray();

        var failures = new List<string>();
        foreach (var vector in vectors)
        {
            var managed = DecodePlanes(vector);
            var ffmpegPlanes = await DecodePlanesWithFfmpeg(vector, ffmpeg!);
            ComparePlane("Y", managed.Luma, ffmpegPlanes.Luma, vector, failures);
            ComparePlane("U", managed.ChromaU, ffmpegPlanes.ChromaU, vector, failures);
            ComparePlane("V", managed.ChromaV, ffmpegPlanes.ChromaV, vector, failures);
            if (vector.HasAlpha)
            {
                Assert.NotNull(managed.Alpha);
                Assert.NotNull(ffmpegPlanes.Alpha);
                ComparePlane("A", managed.Alpha, ffmpegPlanes.Alpha, vector, failures);
            }
        }

        Assert.True(failures.Count == 0,
            "Managed planes differ from ffmpeg:\n" + string.Join("\n", failures));
    }

    private CorpusCensus ReadCorpusVectors()
    {
        var unique = new Dictionary<string, BinkVector>(StringComparer.Ordinal);
        var textureRecords = 0;
        var rawRecords = 0;
        var binkRecords = 0;
        var format4Records = 0;
        var format5Records = 0;

        foreach (var build in paths.GrannyGames)
        {
            foreach (var file in build.Grn1Files)
            {
                var grn = GrannyFile.Parse(File.ReadAllBytes(file), Path.GetFileName(file));
                foreach (var record in grn.Body?.OfCode(0x0303) ?? [])
                {
                    textureRecords++;
                    var payload = record.Payload;
                    Assert.True(payload.Length >= 12,
                        $"Truncated 0303 record in {file}: {payload.Length} bytes.");
                    var width = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(payload.Span));
                    var height = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(payload.Span[4..]));
                    var format = BinaryPrimitives.ReadUInt32LittleEndian(payload.Span[8..]);
                    if (format == 0)
                    {
                        rawRecords++;
                        continue;
                    }

                    Assert.True(format is 4 or 5,
                        $"Unexpected 0303 format {format} in {file}.");
                    var bink = payload[12..];
                    Assert.True(bink.Length >= 40 && bink.Span[..4].SequenceEqual("BIKi"u8),
                        $"0303 fmt={format} is not a complete BIKi stream in {file}.");
                    var declaredLength = checked(
                        (int)BinaryPrimitives.ReadUInt32LittleEndian(bink.Span[4..]) + 8);
                    Assert.Equal(bink.Length, declaredLength);
                    Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(bink.Span[8..]));
                    Assert.Equal(
                        checked((uint)bink.Length - 52),
                        BinaryPrimitives.ReadUInt32LittleEndian(bink.Span[12..]));
                    Assert.Equal(
                        52u,
                        BinaryPrimitives.ReadUInt32LittleEndian(bink.Span[44..]) & ~1u);
                    Assert.Equal(
                        checked((uint)bink.Length),
                        BinaryPrimitives.ReadUInt32LittleEndian(bink.Span[48..]) & ~1u);
                    Assert.Equal(width, checked((int)BinaryPrimitives.ReadUInt32LittleEndian(bink.Span[20..])));
                    Assert.Equal(height, checked((int)BinaryPrimitives.ReadUInt32LittleEndian(bink.Span[24..])));

                    var hasAlpha =
                        (BinaryPrimitives.ReadUInt32LittleEndian(bink.Span[36..]) & 0x00100000) != 0;
                    Assert.Equal(format == 5, hasAlpha);
                    binkRecords++;
                    format4Records += format == 4 ? 1 : 0;
                    format5Records += format == 5 ? 1 : 0;

                    var bytes = bink.ToArray();
                    var hash = Sha256(bytes);
                    var source = $"{build.Game}/{Path.GetRelativePath(build.InstalledDir, file)}";
                    var vector = new BinkVector(
                        source, hash, width, height, format, hasAlpha, bytes);
                    if (unique.TryGetValue(hash, out var prior))
                    {
                        Assert.Equal((prior.Width, prior.Height, prior.Format, prior.HasAlpha),
                            (vector.Width, vector.Height, vector.Format, vector.HasAlpha));
                        Assert.True(prior.Bink.Span.SequenceEqual(vector.Bink.Span),
                            $"SHA-256 collision between {prior.Source} and {vector.Source}.");
                    }
                    else
                    {
                        unique.Add(hash, vector);
                    }
                }
            }
        }

        return new CorpusCensus(
            textureRecords, rawRecords, binkRecords, format4Records, format5Records, unique);
    }

    private static PixelComparison Compare(
        byte[] actual, byte[] expected, int width, int height, string context)
    {
        long directError = 0;
        long redBlueSwapError = 0;
        long verticalFlipError = 0;
        var maximumDelta = -1;
        var maximumIndex = 0;
        var channelSignedError = new long[3];
        var channelAbsoluteError = new long[3];
        var channelMinimum = new[] { int.MaxValue, int.MaxValue, int.MaxValue };
        var channelMaximum = new[] { int.MinValue, int.MinValue, int.MinValue };
        var channelNonzero = new int[3];

        for (var pixel = 0; pixel < width * height; pixel++)
        {
            var offset = pixel * 4;
            if (actual[offset + 3] != expected[offset + 3])
            {
                var x = pixel % width;
                var y = pixel / width;
                Assert.Fail(
                    $"Alpha differs at ({x},{y}) for {context}: " +
                    $"{actual[offset + 3]} != {expected[offset + 3]}.");
            }

            for (var channel = 0; channel < 3; channel++)
            {
                var signedDelta = actual[offset + channel] - expected[offset + channel];
                var delta = Math.Abs(signedDelta);
                directError += delta;
                channelSignedError[channel] += signedDelta;
                channelAbsoluteError[channel] += delta;
                channelMinimum[channel] = Math.Min(channelMinimum[channel], signedDelta);
                channelMaximum[channel] = Math.Max(channelMaximum[channel], signedDelta);
                channelNonzero[channel] += delta == 0 ? 0 : 1;
                if (delta > maximumDelta)
                {
                    maximumDelta = delta;
                    maximumIndex = offset + channel;
                }
            }

            redBlueSwapError += Math.Abs(actual[offset] - expected[offset + 2]);
            redBlueSwapError += Math.Abs(actual[offset + 1] - expected[offset + 1]);
            redBlueSwapError += Math.Abs(actual[offset + 2] - expected[offset]);

            var flippedOffset = (((height - 1 - (pixel / width)) * width) + (pixel % width)) * 4;
            for (var channel = 0; channel < 3; channel++)
            {
                verticalFlipError +=
                    Math.Abs(actual[offset + channel] - expected[flippedOffset + channel]);
            }
        }

        var maximumPixel = maximumIndex / 4;
        var pixelCount = width * height;
        const string channelNames = "RGB";
        var channelSummary = string.Join(
            "; ",
            Enumerable.Range(0, 3).Select(channel =>
                $"{channelNames[channel]}: signed mean " +
                $"{channelSignedError[channel] / (double)pixelCount:F6}, MAE " +
                $"{channelAbsoluteError[channel] / (double)pixelCount:F6}, range " +
                $"{channelMinimum[channel]}..{channelMaximum[channel]}, " +
                $"nonzero {channelNonzero[channel]}/{pixelCount}"));
        return new PixelComparison(
            maximumDelta,
            maximumPixel % width,
            maximumPixel / width,
            "RGB"[maximumIndex % 4],
            directError / (double)(width * height * 3),
            directError,
            redBlueSwapError,
            verticalFlipError,
            channelSummary);
    }

    private static void AssertGrannyIntegration(BinkVector vector, BinkImage managed)
    {
        var payload = new byte[12 + vector.Bink.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, checked((uint)vector.Width));
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4), checked((uint)vector.Height));
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(8), vector.Format);
        vector.Bink.Span.CopyTo(payload.AsSpan(12));
        var record = new GrannyRecord
        {
            Tag = 0xca5e0303,
            Payload = payload,
            DescendantCount = 0,
        };

        var texture = GrnModelBuilder.DecodeRawTexture(record, "bink-integration");
        Assert.NotNull(texture);
        Assert.Equal("bink-integration", texture.Name);
        Assert.Equal(vector.Width, texture.Width);
        Assert.Equal(vector.Height, texture.Height);
        Assert.Equal(vector.HasAlpha, texture.HasTransparency);
        Assert.False(texture.HasSoftAlpha);

        var png = LooseImageFile.Decode(texture.PngBytes, "bink-integration.png");
        Assert.Equal(vector.Width, png.Width);
        Assert.Equal(vector.Height, png.Height);
        Assert.Equal(managed.Rgba, png.Rgba);
    }

    private static string? FindFfmpeg()
    {
        var executable = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
                     .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(directory.Trim('"'), executable);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static async Task<DecodedPlanes> DecodePlanesWithFfmpeg(
        BinkVector vector, string ffmpeg)
    {
        var temporaryPath = Path.Combine(
            Path.GetTempPath(), $"awe-bink-plane-{Guid.NewGuid():N}.bik");
        try
        {
            await File.WriteAllBytesAsync(temporaryPath, vector.Bink.ToArray());
            var start = new ProcessStartInfo(ffmpeg)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            start.ArgumentList.Add("-hide_banner");
            start.ArgumentList.Add("-loglevel");
            start.ArgumentList.Add("error");
            start.ArgumentList.Add("-i");
            start.ArgumentList.Add(temporaryPath);
            start.ArgumentList.Add("-frames:v");
            start.ArgumentList.Add("1");
            start.ArgumentList.Add("-pix_fmt");
            start.ArgumentList.Add(vector.HasAlpha ? "yuva420p" : "yuv420p");
            start.ArgumentList.Add("-f");
            start.ArgumentList.Add("rawvideo");
            start.ArgumentList.Add("pipe:1");

            using var process = Process.Start(start) ??
                throw new InvalidOperationException("Could not start ffmpeg.");
            using var output = new MemoryStream();
            var stdout = process.StandardOutput.BaseStream.CopyToAsync(output);
            var stderr = process.StandardError.ReadToEndAsync();
            await Task.WhenAll(stdout, process.WaitForExitAsync());
            var diagnostics = await stderr;
            Assert.True(process.ExitCode == 0,
                $"ffmpeg failed for {vector.Source} with exit {process.ExitCode}: {diagnostics}");

            var bytes = output.ToArray();
            var lumaSize = checked(vector.Width * vector.Height);
            var chromaSize = lumaSize / 4;
            var expectedSize = lumaSize + (2 * chromaSize) + (vector.HasAlpha ? lumaSize : 0);
            Assert.Equal(expectedSize, bytes.Length);
            var offset = 0;
            var luma = bytes.AsSpan(offset, lumaSize).ToArray();
            offset += lumaSize;
            var chromaU = bytes.AsSpan(offset, chromaSize).ToArray();
            offset += chromaSize;
            var chromaV = bytes.AsSpan(offset, chromaSize).ToArray();
            offset += chromaSize;
            var alpha = vector.HasAlpha ? bytes.AsSpan(offset, lumaSize).ToArray() : null;
            return new DecodedPlanes(alpha, luma, chromaU, chromaV);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }

    private static void ComparePlane(
        string label,
        byte[] managed,
        byte[] ffmpeg,
        BinkVector vector,
        List<string> failures)
    {
        Assert.Equal(managed.Length, ffmpeg.Length);
        var differenceCount = 0;
        var firstDifference = -1;
        var maximumDelta = 0;
        long absoluteError = 0;
        for (var index = 0; index < managed.Length; index++)
        {
            var delta = Math.Abs(managed[index] - ffmpeg[index]);
            if (delta == 0)
            {
                continue;
            }

            differenceCount++;
            firstDifference = firstDifference < 0 ? index : firstDifference;
            maximumDelta = Math.Max(maximumDelta, delta);
            absoluteError += delta;
        }

        if (differenceCount != 0)
        {
            failures.Add(
                $"{vector.Source} {label}: {differenceCount}/{managed.Length} bytes differ, " +
                $"first offset {firstDifference} ({managed[firstDifference]} vs " +
                $"{ffmpeg[firstDifference]}), max {maximumDelta}, " +
                $"MAE {absoluteError / (double)managed.Length:F6}, SHA-256 " +
                $"{Sha256(managed)}/{Sha256(ffmpeg)}.");
        }
    }

    private static DecodedPlanes DecodePlanes(BinkVector vector)
    {
        var bytes = vector.Bink;
        var frameOffset = checked((int)(
            BinaryPrimitives.ReadUInt32LittleEndian(bytes.Span[44..]) & ~1u));
        var frame = bytes[frameOffset..];
        var offset = 0;
        byte[]? alpha = null;
        if (vector.HasAlpha)
        {
            alpha = ReadPlane(frame, ref offset, vector.Width, vector.Height);
        }

        var luma = ReadPlane(frame, ref offset, vector.Width, vector.Height);
        var chromaReader = new BinkBitReader(frame[offset..]);
        var chromaV = BinkPlaneDecoder.Decode(
            chromaReader, vector.Width / 2, vector.Height / 2);
        var chromaU = BinkPlaneDecoder.Decode(
            chromaReader, vector.Width / 2, vector.Height / 2);
        return new DecodedPlanes(alpha, luma, chromaU, chromaV);
    }

    private static byte[] ReadPlane(
        ReadOnlyMemory<byte> frame, ref int offset, int width, int height)
    {
        var byteCount = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(frame.Span[offset..]));
        var reader = new BinkBitReader(frame.Slice(offset + sizeof(uint), byteCount - sizeof(uint)));
        var plane = BinkPlaneDecoder.Decode(reader, width, height);
        offset += byteCount;
        return plane;
    }

    private static string Sha256(ReadOnlySpan<byte> bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private sealed record BinkVector(
        string Source,
        string PayloadSha256,
        int Width,
        int Height,
        uint Format,
        bool HasAlpha,
        ReadOnlyMemory<byte> Bink);

    private sealed record CorpusCensus(
        int TextureRecords,
        int RawRecords,
        int BinkRecords,
        int Format4Records,
        int Format5Records,
        IReadOnlyDictionary<string, BinkVector> Unique);

    private sealed record PixelComparison(
        int MaximumRgbDelta,
        int MaximumX,
        int MaximumY,
        char MaximumChannel,
        double MeanRgbDelta,
        long DirectError,
        long RedBlueSwapError,
        long VerticalFlipError,
        string ChannelSummary);

    private sealed record DecodedPlanes(
        byte[]? Alpha,
        byte[] Luma,
        byte[] ChromaU,
        byte[] ChromaV);
}
