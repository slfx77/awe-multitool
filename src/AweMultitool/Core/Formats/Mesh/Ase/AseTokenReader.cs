using System.Globalization;
using System.Numerics;

namespace AweMultitool.Core.Formats.Mesh.Ase;

/// <summary>
///     Whitespace-delimited tokeniser over ASE text, with brace nesting tracked so a handler can stop at
///     the end of its own block and unknown constructs can be skipped whole.
/// </summary>
internal sealed class AseTokenReader(string text, string name, bool strict = false, CancellationToken cancellationToken = default)
{
    private const int MaximumStrictTokenCharacters = 1024 * 1024;
    private const int MaximumStrictDepth = 128;
    private const int MaximumStrictElements = 4_000_000;
    private int _depth;
    private int _position;
    private int _declaredElements;

    /// <summary>Whether exact source domains and complete syntax are required.</summary>
    internal bool IsStrict => strict;

    /// <summary>Checks cancellation without depending on the next token allocation.</summary>
    internal void CheckCancellation() => cancellationToken.ThrowIfCancellationRequested();

    /// <summary>Rejects a failed source invariant only for strict parsing.</summary>
    internal void Require(bool condition, string message)
    {
        CheckCancellation();
        if (strict && !condition) throw Error(message);
    }

    /// <summary>Charges aggregate strict element storage before an array or collection is extended.</summary>
    internal void ChargeElements(int count)
    {
        if (!strict) return;
        CheckCancellation();
        if (count < 0 || count > MaximumStrictElements - _declaredElements)
            throw Error("The aggregate declared element budget is exceeded.");
        _declaredElements += count;
    }

    /// <summary>Constructs a source-local malformed-input diagnostic without retaining parser state.</summary>
    internal InvalidDataException Error(string message) => new($"'{name}': {message} at offset {_position}.");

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
            if (strict) throw Error("Expected a top-level tag.");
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
        Require(target > 0, "A block was not opened.");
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
                if (strict) throw Error("An unexpected nested block has no tag.");
                _depth++;
                continue;
            }

            if (token.StartsWith('*') && _depth == target)
            {
                tag = token;
                return true;
            }
            if (strict) throw Error("Unexpected value after a complete tag.");
        }

        Require(false, "The block has no closing brace.");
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
                OpenBlock();
                return;
            }
            if (strict) throw Error("Expected an opening brace.");
        }

        throw new InvalidDataException($"'{name}': expected '{{' at offset {_position}.");
    }

    /// <summary>
    ///     Skips a tag's value: a whole brace block if one follows, otherwise the rest of the line.
    /// </summary>
    public void SkipValue()
    {
        if (strict)
        {
            SkipStrictValue();
            return;
        }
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

    /// <summary>Reads an invariant integer, retaining legacy zero fallback outside strict parsing.</summary>
    public int ReadInt()
    {
        if (TryReadToken(out var token) && int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            return value;
        if (strict) throw Error("Expected a complete integer value.");
        return 0;
    }

    /// <summary>Reads a count, rejecting values that cannot describe a real mesh.</summary>
    public int ReadCount()
    {
        var value = ReadInt();
        if (value < 0 || value > 4_000_000)
        {
            throw new InvalidDataException($"'{name}': implausible element count {value} at offset {_position}.");
        }

        ChargeElements(value);
        return value;
    }

    /// <summary>Reads an invariant scalar, rejecting missing or nonfinite values in strict mode.</summary>
    public float ReadFloat()
    {
        if (TryReadToken(out var token) && float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            if (strict && !float.IsFinite(value)) throw Error("A scalar value is nonfinite.");
            return value;
        }
        if (strict) throw Error("Expected a complete scalar value.");
        return 0f;
    }

    /// <summary>Reads three source scalars without changing their coordinate domain.</summary>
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
            if (strict) throw Error("Expected a string value.");
            return "";
        }

        if (text[_position] != '"')
        {
            var found = TryReadToken(out var token);
            Require(found && token is not ("{" or "}") && !token.StartsWith('*'), "Expected a string value.");
            return found ? token : "";
        }

        if (strict)
        {
            var quoted = ReadQuotedToken();
            return quoted[1..^1];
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
        if (strict)
        {
            var start = _position;
            while (_position < text.Length && text[_position] is not ('\n' or '{' or '}'))
            {
                AdvanceChecked(start);
            }
            return text.AsSpan(start, _position - start);
        }
        var end = text.IndexOf('\n', _position);
        if (end < 0)
        {
            end = text.Length;
        }

        var line = text.AsSpan(_position, end - _position);
        _position = end;
        return line;
    }

    /// <summary>Reads one bounded token, preserving braces inside quoted strict values.</summary>
    private bool TryReadToken(out string token)
    {
        SkipWhitespace();
        if (_position >= text.Length)
        {
            token = "";
            return false;
        }

        var c = text[_position];
        if (strict && c == '"')
        {
            token = ReadQuotedToken();
            return true;
        }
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
            AdvanceChecked(start);
        }

        token = text[start.._position];
        return token.Length > 0;
    }

    /// <summary>Skips whitespace with periodic cancellation on long source ranges.</summary>
    private void SkipWhitespace()
    {
        CheckCancellation();
        while (_position < text.Length && char.IsWhiteSpace(text[_position]))
        {
            if ((_position & 4095) == 0) CheckCancellation();
            _position++;
        }
    }

    /// <summary>Skips unknown source syntax without consuming a following tag or hiding an unmatched brace.</summary>
    private void SkipStrictValue()
    {
        while (true)
        {
            var save = _position;
            if (!TryReadToken(out var token)) return;
            if (token == "}" || token.StartsWith('*')) { _position = save; return; }
            if (token != "{") continue;
            var target = _depth;
            OpenBlock();
            while (_depth > target)
            {
                if (!TryReadToken(out var inner)) throw Error("An unknown block has no closing brace.");
                if (inner == "{") OpenBlock();
                else if (inner == "}") _depth--;
            }
            return;
        }
    }

    /// <summary>Retains a complete quoted token, including delimiters, with bounded size and cancellation.</summary>
    private string ReadQuotedToken()
    {
        var start = _position++;
        while (_position < text.Length && text[_position] != '"') AdvanceChecked(start);
        if (_position == text.Length) throw Error("A quoted string has no closing quote.");
        AdvanceChecked(start);
        return text[start.._position];
    }

    /// <summary>Advances a token scan and checks strict text limits without a large temporary token.</summary>
    private void AdvanceChecked(int start)
    {
        if ((_position & 4095) == 0) CheckCancellation();
        _position++;
        if (strict && _position - start > MaximumStrictTokenCharacters)
            throw Error("The token or face-record text budget is exceeded.");
    }

    /// <summary>Opens one brace level while bounding strict recursive parser depth.</summary>
    private void OpenBlock()
    {
        if (strict && _depth >= MaximumStrictDepth) throw Error("The source nesting budget is exceeded.");
        _depth++;
    }
}
