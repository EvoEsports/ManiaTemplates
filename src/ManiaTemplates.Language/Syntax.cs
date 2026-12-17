using System.Collections.Generic;
using System.Linq;

namespace ManiaTemplates.Language;

internal enum MtValuePartKind
{
    /// <summary>Literal text.</summary>
    Text,

    /// <summary>A <c>{{ }}</c> expression.</summary>
    Expression,

    /// <summary>A <c>{! !}</c> expression, inserted as code. Only in scripts.</summary>
    Raw
}

/// <param name="Text">The text; an expression without its delimiters and surrounding blanks.</param>
internal sealed record MtValuePart(MtValuePartKind Kind, string Text, MtPosition Position);

/// <summary>
/// The value of an attribute or a text: literal text with <c>{{ }}</c> expressions.
/// </summary>
internal sealed record MtValue(IReadOnlyList<MtValuePart> Parts, MtPosition Position)
{
    /// <summary>Exactly one expression: a typed value, not an interpolated string.</summary>
    public bool IsExpression => Parts.Count == 1 && Parts[0].Kind == MtValuePartKind.Expression;

    public bool IsConstant => Parts.All(static p => p.Kind == MtValuePartKind.Text);

    /// <summary>The text of a constant value.</summary>
    public string Text => string.Concat(Parts.Select(static p => p.Text));
}

internal sealed record MtAttribute(string Name, MtValue Value, MtPosition Position);

internal enum MtFlowKind
{
    If,
    ElseIf,
    Else,
    Foreach,
    For
}

/// <param name="Code">The condition, or the header of the loop; empty for <c>else</c>.</param>
internal sealed record MtFlow(MtFlowKind Kind, string Code, MtPosition Position);

internal abstract record MtNode(MtPosition Position);

internal abstract record MtControlledNode(MtPosition Position, MtFlow? Flow) : MtNode(Position);

internal sealed record MtText(MtValue Value) : MtNode(Value.Position);

internal sealed record MtComment(string Text, MtPosition Position) : MtNode(Position);

/// <summary>An element written as it is.</summary>
internal sealed record MtElement(string Name, IReadOnlyList<MtAttribute> Attributes, IReadOnlyList<MtNode> Children, MtFlow? Flow, MtPosition Position)
    : MtControlledNode(Position, Flow);

/// <summary>A <c>&lt;template&gt;</c> that groups children without an element.</summary>
internal sealed record MtFragment(IReadOnlyList<MtNode> Children, MtFlow? Flow, MtPosition Position) : MtControlledNode(Position, Flow);

/// <param name="Name">The name; empty for the default slot.</param>
internal sealed record MtSlot(string Name, MtPosition Position) : MtNode(Position);

internal sealed record MtFiller(string Slot, IReadOnlyList<MtNode> Children, MtPosition Position);

/// <summary>The use of a component: its attributes are the properties, the other children fill the default slot.</summary>
/// <param name="Tag">The tag as written, with its prefix.</param>
internal sealed record MtComponentUse(string Tag, IReadOnlyList<MtAttribute> Properties, IReadOnlyList<MtNode> Content, IReadOnlyList<MtFiller> Fillers,
    MtFlow? Flow, MtPosition Position) : MtControlledNode(Position, Flow)
{
    /// <summary>The component the tag names; set by the binder.</summary>
    public MtComponentSignature? Target { get; internal set; }
}

/// <param name="Default">The text of the default; null for a required property.</param>
internal sealed record MtProperty(string Type, string Name, string? Default, MtPosition Position);

internal sealed record MtUsing(string Namespace, MtPosition Position);

/// <param name="Resource">The resource whose text is the script; null for an inline script.</param>
/// <param name="Shared">The script keeps the names of its shared variables and custom events; no prefix is put before them.</param>
internal sealed record MtScript(string? Resource, bool Once, bool Shared, IReadOnlyList<MtValuePart> Parts, MtPosition Position);

internal sealed record MtTemplate(MtValue? Layer, IReadOnlyList<MtNode> Children, MtPosition Position);

/// <summary>A parsed template file.</summary>
/// <param name="Key">The folders of the project and the name, joined by dots; with the root namespace it makes the class.</param>
/// <param name="Name">The file name without extension; a C# name, and what a tag is called.</param>
/// <param name="Model">The own model type; null when the model is generated from the properties.</param>
/// <param name="Scripts">All scripts, in order, also those that stand inside the template.</param>
internal sealed record MtComponent(string Key, string Name, string? Model, IReadOnlyList<MtProperty> Properties, IReadOnlyList<MtUsing> Usings,
    MtTemplate? Template, IReadOnlyList<MtScript> Scripts, MtPosition Position)
{
    /// <summary>The slots the template writes; the default slot is the empty name.</summary>
    public IReadOnlyList<string> Slots => Template is null ? new List<string>() : SlotCollector.Collect(Template.Children);

    /// <summary>The namespace of the template's class.</summary>
    public string Namespace(string rootNamespace) => MtNames.Namespace(Key, rootNamespace);

    /// <summary>The component's full name: its namespace and name.</summary>
    public string FullName(string rootNamespace) => MtNames.Qualify(Namespace(rootNamespace), Name);

    /// <summary>What other templates see of this component; for an own model type, the members of the type as the caller found them.</summary>
    public MtComponentSignature SignatureIn(string rootNamespace, OwnModel? own) => new(FullName(rootNamespace), Name, Model,
        own is null ? Properties.Select(static p => new MtPropertySignature(p.Name, p.Type, p.Default is null)).ToList() : own.Members,
        Slots, ModelClrType: own?.ClrType);
}

/// <summary>An own model type of a component (<c>&lt;component model="..."&gt;</c>) as the compilation or the loaded assemblies know it.</summary>
/// <param name="ClrType">The type with its namespace, as C# writes it from anywhere (<c>global::Ns.Type</c>).</param>
/// <param name="Members">The public members a template can set: its properties.</param>
internal sealed record OwnModel(string ClrType, IReadOnlyList<MtPropertySignature> Members);

internal sealed record MtPropertySignature(string Name, string Type, bool Required);

/// <summary>A tag the project's templates can't resolve themselves: its name and the full names it may be, in lookup order.</summary>
internal sealed record MtTagRequest(string Name, IReadOnlyList<string> FullNames);

/// <summary>What a tag needs to know of a component: from a template of the project or from a component library.</summary>
/// <param name="Model">The own model type; its members are the properties, which are then not checked.</param>
/// <param name="Slots">The slots the component writes; the default slot is the empty name.</param>
/// <param name="FullName">The namespace and the name; with <c>Template</c> the class that writes the component.</param>
/// <param name="ClrType">The class that writes the component, for a component of a library; derived from the full name for a template of the project.</param>
/// <param name="ModelClrType">The model of that class.</param>
internal sealed record MtComponentSignature(string FullName, string Name, string? Model, IReadOnlyList<MtPropertySignature> Properties,
    IReadOnlyList<string> Slots, string? ClrType = null, string? ModelClrType = null);

internal static class SlotCollector
{
    public static List<string> Collect(IReadOnlyList<MtNode> nodes)
    {
        var names = new List<string>();
        Walk(nodes, names);
        return names;
    }

    private static void Walk(IEnumerable<MtNode> nodes, List<string> names)
    {
        foreach (var node in nodes)
        {
            switch (node)
            {
                case MtSlot slot when !names.Contains(slot.Name):
                    names.Add(slot.Name);
                    break;
                case MtElement element:
                    Walk(element.Children, names);
                    break;
                case MtFragment fragment:
                    Walk(fragment.Children, names);
                    break;
                case MtComponentUse use:
                    Walk(use.Content, names);
                    foreach (var filler in use.Fillers)
                    {
                        Walk(filler.Children, names);
                    }

                    break;
            }
        }
    }
}
