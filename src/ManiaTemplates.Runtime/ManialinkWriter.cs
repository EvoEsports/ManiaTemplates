using System.Collections.Frozen;
using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace ManiaTemplates.Runtime;

/// <summary>
/// Writes the XML of a manialink; what the generated code of a template calls. Numbers are formatted with the invariant culture,
/// '$' of a <see cref="string"/> is escaped, and attributes that are empty or equal the game's default are left out.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed partial class ManialinkWriter
{
    // What the game assumes for an attribute that is left out; an attribute with that value is not written
    private static readonly FrozenDictionary<string, string> _defaults = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["pos"] = "0 0",
        ["size"] = "0 0",
        ["z-index"] = "0",
        ["rot"] = "0",
        ["scriptevents"] = "0",
        ["textemboss"] = "0",
        ["autonewline"] = "0",
        ["maxline"] = "0",
        ["translate"] = "0",
        ["scale"] = "1",
        ["opacity"] = "1",
        ["valign"] = "top",
        ["halign"] = "left"
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private readonly StringBuilder _output = new();
    private readonly XmlWriter _xml;
    private readonly string _name;
    private readonly StringBuilder _attribute = new();
    private string? _attributeName;
    private int _depth;
    private bool _finished;

    /// <param name="name">The name of the manialink, normally the key of the template.</param>
    /// <param name="context">The context of the render.</param>
    /// <param name="layer">The layer the manialink is shown on; the default layer when null.</param>
    /// <param name="scriptPrefix">Put before the names of script variables and custom events that are shared between manialinks; see <see cref="ScriptAssembler"/>.</param>
    public ManialinkWriter(string name, RenderContext context, string? layer = null, string scriptPrefix = "")
    {
        _name = name;
        Context = context;
        Scripts = new ScriptAssembler(scriptPrefix);
        _xml = XmlWriter.Create(_output, new XmlWriterSettings
        {
            OmitXmlDeclaration = true,
            ConformanceLevel = ConformanceLevel.Fragment,
            Indent = false,
            NewLineHandling = NewLineHandling.None,
            CheckCharacters = true
        });

        _xml.WriteStartElement("manialink");
        _xml.WriteAttributeString("version", "3");
        _xml.WriteAttributeString("name", Sanitize(name));
        if (layer is not null)
        {
            _xml.WriteAttributeString("layer", Sanitize(layer));
        }
    }

    /// <summary>What the render knows besides the model.</summary>
    public RenderContext Context { get; }

    /// <summary>The scripts of the manialink; written as one block at the end.</summary>
    public ScriptAssembler Scripts { get; }

    /// <summary>Opens an element; generated code closes it with <see cref="EndElement"/>.</summary>
    public void StartElement(string name)
    {
        _xml.WriteStartElement(name);
        _depth++;
    }

    /// <summary>Closes an element; an element without content is written self-closing.</summary>
    public void EndElement()
    {
        _xml.WriteEndElement();
        _depth--;
    }

    /// <summary>Starts an attribute, which is made of literals and values until <see cref="EndAttribute"/>.</summary>
    public void StartAttribute(string name)
    {
        _attributeName = name;
        _attribute.Clear();
    }

    /// <summary>The text the author wrote, as it is.</summary>
    public void Literal(string text) => _attribute.Append(text);

    /// <summary>The value of an expression; a <see cref="bool"/> is <c>1</c> or <c>0</c>, as the game reads its attributes.</summary>
    public void Value<T>(T value) => _attribute.Append(value is bool flag ? (flag ? "1" : "0") : Format(value));

    /// <summary>Ends the attribute and writes it, unless it equals the default of the game.</summary>
    public void EndAttribute()
    {
        var name = _attributeName ?? throw new InvalidOperationException("No attribute is started.");
        _attributeName = null;
        var value = Sanitize(_attribute.ToString());
        if (!IsDefault(name, value))
        {
            _xml.WriteAttributeString(name, value);
        }
    }

    /// <summary>An attribute that is only text the author wrote.</summary>
    public void Attribute(string name, string literal)
    {
        StartAttribute(name);
        Literal(literal);
        EndAttribute();
    }

    /// <summary>The text of an element, as the author wrote it.</summary>
    public void TextLiteral(string text) => _xml.WriteString(Sanitize(text));

    /// <summary>The value of an expression as the text of an element.</summary>
    public void Text<T>(T value) => _xml.WriteString(Sanitize(Format(value)));

    /// <summary>An XML comment; runs of dashes are kept valid.</summary>
    public void Comment(string text) => _xml.WriteComment(DashBeforeDash().Replace(Sanitize(text), "- ").TrimEnd('-'));

    [GeneratedRegex("-(?=-)")]
    private static partial Regex DashBeforeDash();

    /// <summary>Closes the manialink, adds the script block and returns the result.</summary>
    public RenderedOutput Finish()
    {
        if (_finished)
        {
            throw new InvalidOperationException("The manialink is finished.");
        }

        if (_depth != 0 || _attributeName is not null)
        {
            throw new InvalidOperationException("An element or an attribute is still open.");
        }

        var script = Scripts.Build();
        if (script is not null)
        {
            _xml.WriteStartElement("script");
            _xml.WriteCData(script);
            _xml.WriteEndElement();
        }

        _xml.WriteEndElement();
        _xml.Flush();
        _finished = true;
        return new RenderedOutput(_name, _output.ToString());
    }

    /// <summary>The text of a value as it is written: invariant, with '$' escaped unless it is <see cref="FormattedText"/>.</summary>
    public static string Format<T>(T value) =>
        value is FormattedText ? Invariant(value) : Invariant(value).Replace("$", "$$", StringComparison.Ordinal);

    /// <summary>The invariant text of a value, as an interpolated string of a template inserts it (no '$' escaping).</summary>
    public static string Invariant<T>(T value) => value switch
    {
        null => "",
        string text => text,
        FormattedText formatted => formatted.Value,
        bool flag => flag ? "true" : "false",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? ""
    };

    /// <summary>Replaces the characters XML 1.0 does not allow.</summary>
    internal static string Sanitize(string text)
    {
        var first = 0;
        while (first < text.Length && XmlConvert.IsXmlChar(text[first]))
        {
            first++;
        }

        if (first == text.Length)
        {
            return text;
        }

        var result = new StringBuilder(text.Length).Append(text, 0, first);
        for (var i = first; i < text.Length; i++)
        {
            if (XmlConvert.IsXmlChar(text[i]))
            {
                result.Append(text[i]);
            }
            else if (i + 1 < text.Length && XmlConvert.IsXmlSurrogatePair(text[i + 1], text[i]))
            {
                result.Append(text[i]).Append(text[++i]);
            }
            else
            {
                result.Append('\uFFFD');
            }
        }

        return result.ToString();
    }

    /// <summary>Whether the attribute says what the game assumes anyway: an empty value, or the default of the attribute.</summary>
    private static bool IsDefault(string name, string value) =>
        value.Length == 0 || (_defaults.TryGetValue(name, out var assumed) && value == assumed);
}
