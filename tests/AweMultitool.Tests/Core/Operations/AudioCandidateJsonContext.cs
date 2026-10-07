using System.Text.Json.Serialization;
using AweMultitool.Core.Formats.Audio;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks catalog JSON compatibility without enabling reflection serialization in the trimmed application.</summary>
[JsonSerializable(typeof(IReadOnlyList<AudioSource>))]
[JsonSerializable(typeof(AudioRef))]
internal sealed partial class AudioCandidateJsonContext : JsonSerializerContext;
