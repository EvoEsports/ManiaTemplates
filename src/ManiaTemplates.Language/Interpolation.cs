using System.Collections.Generic;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ManiaTemplates.Language;

/// <summary>
/// Splits a decoded value into literal text and <c>{{ }}</c> expressions. The end of an expression is found with C#'s lexer:
/// literals of every kind (verbatim, raw, interpolated) are single tokens, braces are counted.
/// </summary>
internal static class Interpolation
{
    /// <param name="value">The decoded value.</param>
    /// <param name="map">Maps a character of the value to its position in the file.</param>
    /// <param name="raw">Whether <c>{! !}</c> is an expression as well (scripts).</param>
    public static MtValue Split(string value, ValueMap map, bool raw, DiagnosticBag bag)
    {
        var parts = new List<MtValuePart>();
        var literal = new StringBuilder();
        var literalStart = 0;
        var i = 0;

        void Flush()
        {
            if (literal.Length > 0)
            {
                parts.Add(new MtValuePart(MtValuePartKind.Text, literal.ToString(), map.At(literalStart)));
                literal.Clear();
            }
        }

        while (i < value.Length)
        {
            var isExpression = Opens(value, i, '{');
            var isRaw = raw && Opens(value, i, '!');
            if (!isExpression && !isRaw)
            {
                if (literal.Length == 0)
                {
                    literalStart = i;
                }

                literal.Append(value[i++]);
                continue;
            }

            Flush();
            var closer = isRaw ? "!}" : "}}";
            var start = i + 2;
            var end = FindEnd(value, start, closer, out var problem);
            if (end < 0)
            {
                bag.Add(MtCodes.Expression, problem == Problem.Nested ? "A '{{' inside an expression." : $"The expression is not closed: '{closer}' is missing.",
                    problem == Problem.Nested ? "Put a space between the braces, as in 'new[] { { 1 } }'." : null, map.At(i));
                return new MtValue(parts, map.At(0));
            }

            var code = value.Substring(start, end - start);
            var lead = code.Length - code.TrimStart().Length;
            parts.Add(new MtValuePart(isRaw ? MtValuePartKind.Raw : MtValuePartKind.Expression, code.Trim(), map.At(start + lead)));
            i = end + 2;
        }

        Flush();
        return new MtValue(parts, map.At(0));
    }

    private static bool Opens(string value, int i, char second) => value[i] == '{' && i + 1 < value.Length && value[i + 1] == second;

    private enum Problem
    {
        Missing,
        Nested
    }

    /// <summary>The index of the closing delimiter, or -1.</summary>
    private static int FindEnd(string value, int start, string closer, out Problem problem)
    {
        problem = Problem.Missing;
        var depth = 0;
        foreach (var token in SyntaxFactory.ParseTokens(value, offset: start, initialTokenPosition: start))
        {
            var at = token.SpanStart;
            if (token.IsKind(SyntaxKind.EndOfFileToken) || (IsLiteral(token) && token.ContainsDiagnostics))
            {
                return -1;
            }

            var closes = at + 1 < value.Length && value[at + 1] == '}' && token.Span.Length == 1;
            if (depth == 0 && closes && value[at] == closer[0])
            {
                return at;
            }

            if (token.IsKind(SyntaxKind.OpenBraceToken))
            {
                if (at + 1 < value.Length && value[at + 1] == '{')
                {
                    problem = Problem.Nested;
                    return -1;
                }

                depth++;
            }
            else if (token.IsKind(SyntaxKind.CloseBraceToken) && depth > 0)
            {
                depth--;
            }
        }

        return -1;
    }

    // A literal that isn't closed is the end of the value, not of the expression
    private static bool IsLiteral(SyntaxToken token) =>
        token.IsKind(SyntaxKind.StringLiteralToken) || token.IsKind(SyntaxKind.CharacterLiteralToken) || token.IsKind(SyntaxKind.InterpolatedStringToken)
        || token.IsKind(SyntaxKind.SingleLineRawStringLiteralToken) || token.IsKind(SyntaxKind.MultiLineRawStringLiteralToken)
        || token.IsKind(SyntaxKind.Utf8StringLiteralToken);
}
