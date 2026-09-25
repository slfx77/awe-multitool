// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Gen4;

namespace AweMultitool.Core.Browsing;

/// <summary>One original definition or script occurrence with decoded content independent of its retired input stream.</summary>
public sealed class Gen4TextSource
{
    /// <summary>Retains a decoded definition and its original occurrence path without copying or reopening source bytes.</summary>
    /// <param name="path">The exact source path, including directories that distinguish duplicate names.</param>
    /// <param name="definition">The fully parsed definition and its ordered properties.</param>
    /// <exception cref="ArgumentNullException">The path or definition is null.</exception>
    public Gen4TextSource(string path, DefFile definition)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(definition);
        Path = path;
        Definition = definition;
    }

    /// <summary>Retains a decoded script and its original occurrence path without retaining a source handle.</summary>
    /// <param name="path">The exact source path, never reduced to a display filename.</param>
    /// <param name="script">The fully parsed script and its existing classification.</param>
    /// <exception cref="ArgumentNullException">The path or script is null.</exception>
    public Gen4TextSource(string path, Gen4ScriptFile script)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(script);
        Path = path;
        Script = script;
    }

    /// <summary>The original source occurrence path, retained only as metadata after discovery.</summary>
    public string Path { get; }

    /// <summary>The decoded definition, or null when this occurrence contains a script.</summary>
    public DefFile? Definition { get; }

    /// <summary>The decoded script, or null when this occurrence contains a definition.</summary>
    public Gen4ScriptFile? Script { get; }
}
