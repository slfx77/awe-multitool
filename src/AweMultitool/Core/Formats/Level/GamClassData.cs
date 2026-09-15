using System.Text.Json.Serialization;

namespace AweMultitool.Core.Formats.Level;

/// <summary>The embedded resource's shape.</summary>
public sealed class GamClassData
{
    /// <summary>Short game key, <c>jn1</c> or <c>jn2</c>.</summary>
    [JsonPropertyName("game")]
    public string Game { get; init; } = "jn1";

    [JsonPropertyName("title")] public string Title { get; init; } = "";

    /// <summary>The game executable, which is how an install is told apart from its sibling.</summary>
    [JsonPropertyName("executable")]
    public string Executable { get; init; } = "";

    /// <summary>SHA-256 of the executable revision supplying independently verified animation registrations.</summary>
    [JsonPropertyName("executableSha256")]
    public string? ExecutableSha256 { get; init; }

    /// <summary>The verified executable's byte length, used to reject unrelated evidence before buffering it.</summary>
    [JsonPropertyName("executableLength")]
    public long? ExecutableLength { get; init; }

    [JsonPropertyName("classes")] public List<GamClassEntry>? Classes { get; init; }

    /// <summary>Level container stem (lower case) to sky container file name.</summary>
    [JsonPropertyName("levelSkies")]
    public Dictionary<string, string>? LevelSkies { get; init; }

    /// <summary>
    ///     Entity-file stem (lower case) to the container its loader opens. Only the sequel needs this:
    ///     it reuses one container across several entity files, so the <c>&lt;stem&gt;.omt</c> beside
    ///     <c>&lt;stem&gt;.gam</c> pairing that holds in the first game is not enough.
    /// </summary>
    [JsonPropertyName("levelContainers")]
    public Dictionary<string, string>? LevelContainers { get; init; }
}
