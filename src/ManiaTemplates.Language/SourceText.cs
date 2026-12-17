using System;
using System.Collections.Generic;

namespace ManiaTemplates.Language;

/// <summary>
/// The text of one template file and the mapping from offsets to lines and columns.
/// </summary>
internal sealed class SourceText
{
    private readonly List<int> _lineStarts = new() { 0 };

    public SourceText(string path, string text)
    {
        Path = path;
        Text = text.Length > 0 && text[0] == '﻿' ? text.Substring(1) : text;

        for (var i = 0; i < Text.Length; i++)
        {
            if (Text[i] == '\n' || (Text[i] == '\r' && (i + 1 >= Text.Length || Text[i + 1] != '\n')))
            {
                _lineStarts.Add(i + 1);
            }
        }
    }

    public string Path { get; }
    public string Text { get; }

    public MtPosition At(int offset)
    {
        offset = Math.Max(0, Math.Min(offset, Text.Length));
        var line = _lineStarts.BinarySearch(offset);
        if (line < 0)
        {
            line = ~line - 1;
        }

        return new MtPosition(Path, line + 1, offset - _lineStarts[line] + 1);
    }

    /// <summary>The offset of a line and column as the XML parser reports them.</summary>
    public int OffsetOf(int line, int column) => _lineStarts[Math.Max(0, Math.Min(line - 1, _lineStarts.Count - 1))] + column - 1;
}

/// <summary>
/// Maps the characters of a decoded value (entities resolved, line ends normalized) back to the file.
/// </summary>
internal sealed class ValueMap
{
    private readonly SourceText _source;
    private readonly int[] _offsets;

    public ValueMap(SourceText source, int start, string decoded, bool literal)
    {
        _source = source;
        _offsets = new int[decoded.Length + 1];
        var text = source.Text;
        var s = start;
        for (var d = 0; d < decoded.Length; d++)
        {
            _offsets[d] = s;
            if (s >= text.Length)
            {
                continue;
            }

            if (!literal && text[s] == '&')
            {
                var end = text.IndexOf(';', s);
                s = end < 0 ? s + 1 : end + 1;
                if (char.IsHighSurrogate(decoded[d]) && d + 1 < decoded.Length)
                {
                    _offsets[++d] = _offsets[d - 1];
                }
            }
            else if (text[s] == '\r' && s + 1 < text.Length && text[s + 1] == '\n' && decoded[d] != '\r')
            {
                s += 2;
            }
            else
            {
                s++;
            }
        }

        _offsets[decoded.Length] = s;
    }

    public MtPosition At(int index) => _source.At(_offsets[Math.Max(0, Math.Min(index, _offsets.Length - 1))]);
}
