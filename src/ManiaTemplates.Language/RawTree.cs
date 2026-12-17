using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Xml;

namespace ManiaTemplates.Language;

internal enum RawKind
{
    Element,
    Text,
    CData,
    Comment
}

/// <param name="ValueOffset">The offset of the first character after the opening quote.</param>
internal sealed record RawAttribute(string Name, string Value, int NameOffset, int ValueOffset);

/// <param name="Name">The tag name of an element.</param>
/// <param name="Value">The decoded text of a text, CDATA or comment node.</param>
/// <param name="Offset">The offset of the <c>&lt;</c> of an element, or of the first character of the content of the others.</param>
internal sealed record RawNode(RawKind Kind, string Name, string Value, int Offset)
{
    public List<RawAttribute> Attributes { get; } = new();
    public List<RawNode> Children { get; } = new();
}

/// <summary>
/// Reads a template with <c>System.Xml</c>: no namespaces (so <c>ui:Window</c> is a name), no DTD, no resolver.
/// </summary>
internal static class RawReader
{
    private static readonly Regex _where = new(@"\s*Line \d+, position \d+\.?\s*$", RegexOptions.Compiled);

    public static RawNode? Read(SourceText source, DiagnosticBag bag)
    {
        using var text = new StringReader(source.Text);
        using var reader = new XmlTextReader(text)
        {
            Namespaces = false,
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            WhitespaceHandling = WhitespaceHandling.None
        };

        try
        {
            return Build(source, reader);
        }
        catch (XmlException exception)
        {
            var message = _where.Replace(exception.Message, "");
            bag.Add(MtCodes.Xml, message, null, source.At(source.OffsetOf(exception.LineNumber, exception.LinePosition)));
            return null;
        }
    }

    private static RawNode? Build(SourceText source, XmlTextReader reader)
    {
        RawNode? root = null;
        var stack = new Stack<RawNode>();

        while (reader.Read())
        {
            var offset = source.OffsetOf(reader.LineNumber, reader.LinePosition);
            switch (reader.NodeType)
            {
                case XmlNodeType.Element:
                    var node = new RawNode(RawKind.Element, reader.Name, "", offset - 1);
                    var empty = reader.IsEmptyElement;
                    while (reader.MoveToNextAttribute())
                    {
                        var nameOffset = source.OffsetOf(reader.LineNumber, reader.LinePosition);
                        node.Attributes.Add(new RawAttribute(reader.Name, reader.Value, nameOffset, ValueStart(source.Text, nameOffset, reader.Name)));
                    }

                    reader.MoveToElement();
                    if (stack.Count > 0)
                    {
                        stack.Peek().Children.Add(node);
                    }
                    else
                    {
                        root = node;
                    }

                    if (!empty)
                    {
                        stack.Push(node);
                    }

                    break;
                case XmlNodeType.EndElement:
                    stack.Pop();
                    break;
                case XmlNodeType.Text:
                case XmlNodeType.SignificantWhitespace:
                    Add(stack, new RawNode(RawKind.Text, "", reader.Value, offset));
                    break;
                case XmlNodeType.CDATA:
                    Add(stack, new RawNode(RawKind.CData, "", reader.Value, offset));
                    break;
                case XmlNodeType.Comment:
                    Add(stack, new RawNode(RawKind.Comment, "", reader.Value, offset));
                    break;
            }
        }

        return root;
    }

    private static void Add(Stack<RawNode> stack, RawNode node)
    {
        if (stack.Count > 0)
        {
            stack.Peek().Children.Add(node);
        }
    }

    private static int ValueStart(string text, int nameOffset, string name)
    {
        var i = nameOffset + name.Length;
        while (i < text.Length && text[i] != '"' && text[i] != '\'')
        {
            i++;
        }

        return i + 1;
    }
}
