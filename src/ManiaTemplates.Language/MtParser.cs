using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;

namespace ManiaTemplates.Language;

/// <summary>
/// A template file: the path relative to the project (it names the component) and its text.
/// </summary>
public sealed class MtSource
{
    /// <param name="path">The path relative to the project, such as <c>Views/Hello.mt</c>.</param>
    /// <param name="text">The template.</param>
    public MtSource(string path, string text)
    {
        Path = path;
        Text = text;
    }

    /// <summary>The path relative to the project; it names the component.</summary>
    public string Path { get; }

    /// <summary>The template.</summary>
    public string Text { get; }
}

internal sealed class MtParseResult
{
    public MtParseResult(MtComponent? component, IReadOnlyList<MtDiagnostic> diagnostics)
    {
        Component = component;
        Diagnostics = diagnostics;
    }

    /// <summary>The component; null when the file is not well-formed XML or has no <c>&lt;component&gt;</c> root.</summary>
    public MtComponent? Component { get; }

    public IReadOnlyList<MtDiagnostic> Diagnostics { get; }
}

/// <summary>
/// Parses a template file into the syntax model. Nothing is resolved here; see <see cref="MtBinder"/>.
/// </summary>
internal static class MtParser
{
    public static MtParseResult Parse(MtSource source)
    {
        var bag = new DiagnosticBag();
        var text = new SourceText(source.Path, source.Text);
        var root = RawReader.Read(text, bag);
        var component = root is null ? null : new TemplateParser(text, bag).ParseComponent(root);
        return new MtParseResult(component, bag.Items);
    }
}

internal sealed class TemplateParser
{
    private static readonly string[] _flowNames = { "if", "else-if", "else", "foreach", "for" };

    private readonly SourceText _source;
    private readonly DiagnosticBag _bag;
    private readonly List<MtScript> _scripts = new();

    public TemplateParser(SourceText source, DiagnosticBag bag)
    {
        _source = source;
        _bag = bag;
    }

    private MtPosition At(RawNode node) => _source.At(node.Offset);
    private MtPosition At(RawAttribute attribute) => _source.At(attribute.NameOffset);

    private void Error(string code, string message, string? hint, MtPosition position) => _bag.Add(code, message, hint, position);

    /// <summary>The attributes of an element by name; those that are not allowed are reported.</summary>
    private Dictionary<string, RawAttribute> Attributes(RawNode element, string code, params string[] allowed)
    {
        var found = new Dictionary<string, RawAttribute>();
        foreach (var attribute in element.Attributes)
        {
            if (allowed.Contains(attribute.Name))
            {
                found[attribute.Name] = attribute;
            }
            else
            {
                Error(code, $"<{element.Name}> has no attribute '{attribute.Name}'.", $"The attributes are {string.Join(", ", allowed)}.", At(attribute));
            }
        }

        return found;
    }

    public MtComponent? ParseComponent(RawNode root)
    {
        if (root.Name != "component")
        {
            Error(MtCodes.Root, $"The root element is <{root.Name}>.", "A template starts with <component>.", At(root));
            return null;
        }

        var path = _source.Path.Replace('\\', '/');
        var segments = path.Split('/').Where(static s => s.Length > 0).DefaultIfEmpty("").ToArray();
        var name = System.IO.Path.GetFileNameWithoutExtension(segments[segments.Length - 1]);
        segments[segments.Length - 1] = name;
        var key = string.Join(".", segments);
        var invalid = segments.FirstOrDefault(static s => !IsIdentifier(s) || IsKeyword(s));
        if (invalid is not null)
        {
            Error(MtCodes.Name, $"'{invalid}' is not a C# name, so the template has no class name.",
                "Name its file and folders with letters, digits and '_', not starting with a digit and not a keyword.", At(root));
            return null;
        }

        var model = Attributes(root, MtCodes.Structure, "model").TryGetValue("model", out var modelAttribute) ? modelAttribute.Value.Trim() : null;
        var properties = new List<MtProperty>();
        var usings = new List<MtUsing>();
        MtTemplate? template = null;

        foreach (var child in root.Children)
        {
            if (child.Kind is RawKind.Text or RawKind.CData)
            {
                Error(MtCodes.Structure, "Text outside of <template> or <script>.", null, At(child));
            }
            else if (child.Kind == RawKind.Element)
            {
                switch (child.Name)
                {
                    case "template" when template is not null:
                        Error(MtCodes.Structure, "A component has one <template>.", null, At(child));
                        break;
                    case "template":
                        template = ParseTemplate(child);
                        break;
                    case "property":
                        ParseProperty(child, properties, model);
                        break;
                    case "using":
                        ParseUsing(child, usings);
                        break;
                    case "import":
                        Error(MtCodes.Import, "<import> was removed in 0.1: a tag resolves by the namespaces in scope.",
                            "Add <using namespace=\"...\"/> for the component's namespace, or write the qualified tag (<Namespace.Name>).", At(child));
                        break;
                    case "script":
                        ParseScript(child);
                        break;
                    default:
                        Error(MtCodes.Structure, $"<{child.Name}> is not allowed in <component>.", "Allowed: template, property, using, script.", At(child));
                        break;
                }
            }
        }

        return new MtComponent(key, name, model, properties, usings, template, _scripts, At(root));
    }

    private MtTemplate ParseTemplate(RawNode element)
    {
        var layer = Attributes(element, MtCodes.Structure, "layer").TryGetValue("layer", out var attribute) ? Scan(attribute) : null;
        return new MtTemplate(layer, ParseNodes(element), At(element));
    }

    private void ParseProperty(RawNode element, List<MtProperty> properties, string? model)
    {
        var attributes = Attributes(element, MtCodes.Property, "type", "name", "default");
        var type = attributes.TryGetValue("type", out var typeAttribute) ? typeAttribute.Value.Trim() : "";
        var name = attributes.TryGetValue("name", out var nameAttribute) ? nameAttribute.Value.Trim() : "";
        var defaultValue = attributes.TryGetValue("default", out var defaultAttribute) ? defaultAttribute.Value : null;
        var position = At(element);

        string? problem = null, hint = null;
        if (model is not null)
        {
            (problem, hint) = ("The properties come from the model type.", "Remove the <property> or the model attribute.");
        }
        else if (type.Length == 0)
        {
            problem = "A property needs a type.";
        }
        else if (!IsIdentifier(name) || IsKeyword(name) || name.StartsWith("__", StringComparison.Ordinal))
        {
            (problem, hint) = ($"'{name}' is not a valid property name.", "Use a C# identifier that is no keyword and does not start with '__'.");
        }
        else if (properties.Any(p => p.Name == name))
        {
            problem = $"The property '{name}' is declared twice.";
        }
        else if (defaultValue is not null && (defaultValue.Contains("{{") || defaultValue.Contains("{!")))
        {
            problem = "A default is a constant, not an expression.";
        }

        if (problem is null)
        {
            properties.Add(new MtProperty(type, name, defaultValue, position));
        }
        else
        {
            Error(MtCodes.Property, problem, hint, position);
        }
    }

    private void ParseUsing(RawNode element, List<MtUsing> usings)
    {
        var @namespace = Attributes(element, MtCodes.Structure, "namespace").TryGetValue("namespace", out var attribute) ? attribute.Value.Trim() : "";
        if (@namespace.Length == 0)
        {
            Error(MtCodes.Structure, "<using> needs a namespace.", null, At(element));
        }
        else if (usings.All(u => u.Namespace != @namespace))
        {
            usings.Add(new MtUsing(@namespace, At(element)));
        }
    }

    private void ParseScript(RawNode element)
    {
        var attributes = Attributes(element, MtCodes.Structure, "resource", "once", "shared");
        var resource = attributes.TryGetValue("resource", out var resourceAttribute) ? resourceAttribute.Value.Trim() : null;
        var once = attributes.TryGetValue("once", out var onceAttribute) && onceAttribute.Value != "false";
        var shared = attributes.TryGetValue("shared", out var sharedAttribute) && sharedAttribute.Value != "false";

        var parts = new List<MtValuePart>();
        foreach (var child in element.Children)
        {
            if (child.Kind == RawKind.Element)
            {
                Error(MtCodes.Structure, $"<{child.Name}> inside a <script>.", "The text of a script is written as CDATA or as a comment.", At(child));
            }
            else
            {
                parts.AddRange(Interpolation.Split(child.Value, new ValueMap(_source, child.Offset, child.Value, child.Kind != RawKind.Text), true, _bag).Parts);
            }
        }

        if (resource is not null && parts.Count > 0)
        {
            Error(MtCodes.Structure, "A script has a resource or a text, not both.", null, At(element));
        }

        _scripts.Add(new MtScript(resource, once, shared, parts, At(element)));
    }

    private MtValue Scan(RawAttribute attribute) =>
        Interpolation.Split(attribute.Value, new ValueMap(_source, attribute.ValueOffset, attribute.Value, false), false, _bag);

    private List<MtNode> ParseNodes(RawNode parent)
    {
        var nodes = new List<MtNode>();
        foreach (var child in parent.Children)
        {
            switch (child.Kind)
            {
                case RawKind.Comment:
                    nodes.Add(new MtComment(child.Value, At(child)));
                    break;
                case RawKind.Text:
                case RawKind.CData:
                    nodes.Add(new MtText(Interpolation.Split(child.Value, new ValueMap(_source, child.Offset, child.Value, child.Kind == RawKind.CData), false, _bag)));
                    break;
                case RawKind.Element:
                    var node = ParseElement(child);
                    if (node is not null)
                    {
                        nodes.Add(node);
                    }

                    break;
            }
        }

        CheckChains(nodes);
        return nodes;
    }

    private MtNode? ParseElement(RawNode element)
    {
        if (element.Name == "script")
        {
            ParseScript(element);
            return null;
        }

        var flow = ReadFlow(element, out var rest);
        var position = At(element);
        switch (element.Name)
        {
            case "template":
                return ParseFragment(element, rest, flow);
            case "slot":
                return ParseSlot(element, rest, flow);
        }

        var attributes = rest.Select(a => new MtAttribute(a.Name, Scan(a), At(a))).ToList();
        if (element.Name.IndexOf('.') >= 0 || char.IsUpper(element.Name[0]))
        {
            var segments = element.Name.Split('.');
            if (segments.Any(static s => !IsIdentifier(s)) || !char.IsUpper(segments[segments.Length - 1][0]))
            {
                Error(MtCodes.Structure, $"<{element.Name}> is no component name.",
                    "A component is a capitalised name, optionally with its namespace (<Namespace.Name>); an element has no dots.", position);
            }

            return ParseUse(element, attributes, flow);
        }

        return new MtElement(element.Name, attributes, ParseNodes(element), flow, position);
    }

    private MtNode ParseFragment(RawNode element, List<RawAttribute> rest, MtFlow? flow)
    {
        foreach (var attribute in rest)
        {
            if (attribute.Name == "slot")
            {
                Error(MtCodes.Slot, "A slot is filled by a direct child of the component.", "Write the <template slot=\"...\"> inside the tag of the component.", At(attribute));
            }
            else
            {
                Error(MtCodes.ControlFlow, $"A <template> that groups children has no attribute '{attribute.Name}'.",
                    "It takes if, else-if, else, foreach and for. Use an element for other attributes.", At(attribute));
            }
        }

        return new MtFragment(ParseNodes(element), flow, At(element));
    }

    private MtNode ParseSlot(RawNode element, List<RawAttribute> rest, MtFlow? flow)
    {
        var name = "";
        foreach (var attribute in rest)
        {
            if (attribute.Name == "name")
            {
                name = attribute.Value;
                if (!IsIdentifier(name))
                {
                    Error(MtCodes.Slot, $"'{name}' is not a valid slot name.", "A slot name has letters, digits and underscores.", At(attribute));
                }
            }
            else
            {
                Error(MtCodes.Slot, $"A <slot> has no attribute '{attribute.Name}'.", "The only attribute is name.", At(attribute));
            }
        }

        if (flow is not null)
        {
            Error(MtCodes.Slot, $"'{AttributeName(flow.Kind)}' on a <slot>.", "Wrap it: <template if=\"...\"><slot/></template>.", flow.Position);
        }

        if (element.Children.Count > 0)
        {
            Error(MtCodes.Slot, "A <slot> has no content.", null, At(element.Children[0]));
        }

        return new MtSlot(name, At(element));
    }

    private MtNode ParseUse(RawNode element, List<MtAttribute> properties, MtFlow? flow)
    {
        var content = new List<MtNode>();
        var fillers = new List<MtFiller>();
        var rawContent = new RawNode(RawKind.Element, element.Name, "", element.Offset);

        foreach (var child in element.Children)
        {
            var slot = child.Kind == RawKind.Element && child.Name == "template" ? child.Attributes.FirstOrDefault(static a => a.Name == "slot") : null;
            if (slot is null)
            {
                rawContent.Children.Add(child);
                continue;
            }

            fillers.Add(ParseFiller(child, slot, fillers));
        }

        content.AddRange(ParseNodes(rawContent));
        return new MtComponentUse(element.Name, properties, content, fillers, flow, At(element));
    }

    private MtFiller ParseFiller(RawNode element, RawAttribute slot, List<MtFiller> others)
    {
        var name = slot.Value;
        if (name == "default")
        {
            Error(MtCodes.Slot, "The default slot has no name.", "Write the content as plain children of the component.", At(slot));
        }
        else if (!IsIdentifier(name))
        {
            Error(MtCodes.Slot, $"'{name}' is not a valid slot name.", "A slot name has letters, digits and underscores.", At(slot));
        }
        else if (others.Any(f => f.Slot == name))
        {
            Error(MtCodes.Slot, $"The slot '{name}' is filled twice.", null, At(slot));
        }

        foreach (var attribute in element.Attributes.Where(a => a != slot))
        {
            if (_flowNames.Contains(attribute.Name))
            {
                Error(MtCodes.Slot, $"'{attribute.Name}' on the filler of a slot.", "Put the control flow inside the filler.", At(attribute));
            }
            else
            {
                Error(MtCodes.Slot, $"The filler of a slot has no attribute '{attribute.Name}'.", null, At(attribute));
            }
        }

        return new MtFiller(name, ParseNodes(element), At(element));
    }

    private MtFlow? ReadFlow(RawNode element, out List<RawAttribute> rest)
    {
        rest = new List<RawAttribute>();
        MtFlow? flow = null;
        foreach (var attribute in element.Attributes)
        {
            if (!_flowNames.Contains(attribute.Name))
            {
                rest.Add(attribute);
            }
            else if (flow is not null)
            {
                Error(MtCodes.ControlFlow, $"'{AttributeName(flow.Kind)}' and '{attribute.Name}' on one node.", "Nest them: put one on a <template> around the node.", At(attribute));
            }
            else
            {
                flow = MakeFlow(attribute);
            }
        }

        return flow;
    }

    private MtFlow MakeFlow(RawAttribute attribute)
    {
        var kind = attribute.Name switch
        {
            "if" => MtFlowKind.If,
            "else-if" => MtFlowKind.ElseIf,
            "else" => MtFlowKind.Else,
            "foreach" => MtFlowKind.Foreach,
            _ => MtFlowKind.For
        };

        var code = attribute.Value;
        var trimmed = code.Trim();
        var map = new ValueMap(_source, attribute.ValueOffset, code, false);
        var position = map.At(code.Length - code.TrimStart().Length);

        if (kind == MtFlowKind.Else)
        {
            if (trimmed.Length > 0)
            {
                Error(MtCodes.ControlFlow, "'else' takes no value.", "Write else=\"\".", position);
            }
        }
        else if (trimmed.Length == 0)
        {
            Error(MtCodes.ControlFlow, $"'{attribute.Name}' needs C# code.", null, At(attribute));
        }
        else if (kind is MtFlowKind.If or MtFlowKind.ElseIf && trimmed.StartsWith("{{", StringComparison.Ordinal))
        {
            var inner = trimmed.EndsWith("}}", StringComparison.Ordinal) ? trimmed.Substring(2, trimmed.Length - 4).Trim() : trimmed.Substring(2).Trim();
            Error(MtCodes.ControlFlow, $"'{attribute.Name}' takes C# code without braces.", $"Write {attribute.Name}=\"{inner}\".", position);
        }

        return new MtFlow(kind, trimmed, position);
    }

    private void CheckChains(List<MtNode> nodes)
    {
        MtFlowKind? previous = null;
        foreach (var node in nodes)
        {
            if (node is MtComment)
            {
                continue;
            }

            var flow = (node as MtControlledNode)?.Flow;
            if (flow is not null && flow.Kind is MtFlowKind.ElseIf or MtFlowKind.Else
                && previous is not (MtFlowKind.If or MtFlowKind.ElseIf))
            {
                Error(MtCodes.ControlFlow, $"'{AttributeName(flow.Kind)}' without a preceding 'if'.",
                    "An else-if or else follows a node with if or else-if; only blanks and comments may stand between.", flow.Position);
            }

            previous = flow?.Kind;
        }
    }

    private static string AttributeName(MtFlowKind kind) => kind switch
    {
        MtFlowKind.If => "if",
        MtFlowKind.ElseIf => "else-if",
        MtFlowKind.Else => "else",
        MtFlowKind.Foreach => "foreach",
        _ => "for"
    };

    private static bool IsIdentifier(string name) => SyntaxFacts.IsValidIdentifier(name);

    private static bool IsKeyword(string name) => SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None;
}
