using System.Globalization;
using System.Numerics;

namespace AweMultitool.Core.Formats.Mesh.Ase;

/// <summary>
///     Whitespace-delimited tokeniser over ASE text, with brace nesting tracked so a handler can stop at
///     the end of its own block and unknown constructs can be skipped whole.
/// </summary>
internal sealed class AseTokenReader(string text, string name)
{
    private int _depth;
    private int _position;

    /// <summary>Reads the next tag at the top level.</summary>
    public bool TryReadTag(out string tag)
    {
        while (TryReadToken(out var token))
        {
            if (token.StartsWith('*'))
            {
                tag = token;
                return true;
            }
        }

        tag = "";
        return false;
    }

    /// <summary>
    ///     Reads the next tag inside the block that is currently open, returning false at its closing
    ///     brace. Call after <see cref="ExpectBlockOpen" />.
    /// </summary>
    public bool TryReadTagInBlock(out string tag)
    {
        var target = _depth;
        while (TryReadToken(out var token))
        {
            if (token == "}")
            {
                _depth--;
                if (_depth < target)
                {
                    tag = "";
                    return false;
                }

                continue;
            }

            if (token == "{")
            {
                _depth++;
                continue;
            }

            if (token.StartsWith('*') && _depth == target)
            {
                tag = token;
                return true;
            }
        }

        tag = "";
        return false;
    }

    /// <summary>Consumes the opening brace of a block, skipping any values that precede it.</summary>
    public void ExpectBlockOpen()
    {
        while (TryReadToken(out var token))
        {
            if (token == "{")
            {
                _depth++;
                return;
            }
        }

        throw new InvalidDataException($"'{name}': expected '{{' at offset {_position}.");
    }

    /// <summary>
    ///     Skips a tag's value: a whole brace block if one follows, otherwise the rest of the line.
    /// </summary>
    public void SkipValue()
    {
        var lineEnd = text.IndexOf('\n', _position);
        if (lineEnd < 0)
        {
            lineEnd = text.Length;
        }

        var save = _position;
        if (TryReadToken(out var token) && token == "{" && _position <= lineEnd + 1)
        {
            var target = _depth;
            _depth++;
            while (_depth > target && TryReadToken(out var inner))
            {
                if (inner == "{")
                {
                    _depth++;
                }
                else if (inner == "}")
                {
                    _depth--;
                }
            }

            return;
        }

        // Not a block: rewind and drop the remainder of the line.
        _position = Math.Max(save, Math.Min(lineEnd, text.Length));
    }

    public int ReadInt()
    {
        return TryReadToken(out var token) &&
               int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0;
    }

    /// <summary>Reads a count, rejecting values that cannot describe a real mesh.</summary>
    public int ReadCount()
    {
        var value = ReadInt();
        if (value < 0 || value > 4_000_000)
        {
            throw new InvalidDataException($"'{name}': implausible element count {value} at offset {_position}.");
        }

        return value;
    }

    public float ReadFloat()
    {
        return TryReadToken(out var token) &&
               float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0f;
    }

    public Vector3 ReadVector3()
    {
        return new Vector3(ReadFloat(), ReadFloat(), ReadFloat());
    }

    /// <summary>Reads a quoted string, or a bare token when the value is unquoted.</summary>
    public string ReadString()
    {
        SkipWhitespace();
        if (_position >= text.Length)
        {
            return "";
        }

        if (text[_position] != '"')
        {
            return TryReadToken(out var token) ? token : "";
        }

        var start = ++_position;
        var end = text.IndexOf('"', start);
        if (end < 0)
        {
            _position = text.Length;
            return text[start..];
        }

        _position = end + 1;
        return text[start..end];
    }

    /// <summary>Consumes and returns the remainder of the current line.</summary>
    public ReadOnlySpan<char> ReadRestOfLine()
    {
        var end = text.IndexOf('\n', _position);
        if (end < 0)
        {
            end = text.Length;
        }

        var line = text.AsSpan(_position, end - _position);
        _position = end;
        return line;
    }

    private bool TryReadToken(out string token)
    {
        SkipWhitespace();
        if (_position >= text.Length)
        {
            token = "";
            return false;
        }

        var c = text[_position];
        if (c is '{' or '}')
        {
            _position++;
            token = c.ToString();
            return true;
        }

        var start = _position;
        while (_position < text.Length && !char.IsWhiteSpace(text[_position]) &&
               text[_position] != '{' && text[_position] != '}')
        {
            _position++;
        }

        token = text[start.._position];
        return token.Length > 0;
    }

    private void SkipWhitespace()
    {
        while (_position < text.Length && char.IsWhiteSpace(text[_position]))
        {
            _position++;
        }
    }
}