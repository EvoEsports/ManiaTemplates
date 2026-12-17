using System.Collections.Generic;
using ManiaTemplates.Language;
using Microsoft.CodeAnalysis;

namespace ManiaTemplates.Generator;

/// <summary>One descriptor per diagnostic code of the language, so a code has one title and can be configured by its id.</summary>
internal static class TemplateDiagnostics
{
    private static readonly Dictionary<string, DiagnosticDescriptor> _descriptors = new()
    {
        [MtCodes.Xml] = Error(MtCodes.Xml, "The template is not well-formed XML"),
        [MtCodes.Root] = Error(MtCodes.Root, "The template does not start with <component>"),
        [MtCodes.Structure] = Error(MtCodes.Structure, "The template's structure is not valid"),
        [MtCodes.Property] = Error(MtCodes.Property, "A property declaration is not valid"),
        [MtCodes.Expression] = Error(MtCodes.Expression, "An expression is not valid"),
        [MtCodes.ControlFlow] = Error(MtCodes.ControlFlow, "A control flow attribute is not valid"),
        [MtCodes.Slot] = Error(MtCodes.Slot, "A slot is not valid"),
        [MtCodes.Import] = Error(MtCodes.Import, "<import> was removed"),
        [MtCodes.Unresolved] = Error(MtCodes.Unresolved, "A component is not found"),
        [MtCodes.Ambiguous] = Error(MtCodes.Ambiguous, "A tag names more than one component"),
        [MtCodes.UnknownProperty] = Error(MtCodes.UnknownProperty, "A component has no such property"),
        [MtCodes.MissingProperty] = Error(MtCodes.MissingProperty, "A required property is missing"),
        [MtCodes.UnknownSlot] = Error(MtCodes.UnknownSlot, "A component has no such slot"),
        [MtCodes.Unsupported] = Error(MtCodes.Unsupported, "The construct is not supported"),
        [MtCodes.Resource] = Error(MtCodes.Resource, "A script resource is not found"),
        [MtCodes.Model] = Error(MtCodes.Model, "A model type is not found"),
        [MtCodes.Name] = Error(MtCodes.Name, "A template's file or folder name is not a C# name"),
        [MtCodes.Duplicate] = Error(MtCodes.Duplicate, "Two templates make the same class")
    };

    /// <summary>The descriptor of <paramref name="code"/>.</summary>
    public static DiagnosticDescriptor For(string code) => _descriptors[code];

    /// <summary>Every descriptor, for the generator's tests.</summary>
    public static IEnumerable<DiagnosticDescriptor> All => _descriptors.Values;

    private static DiagnosticDescriptor Error(string code, string title) => new(code, title, "{0}", "ManiaTemplates", DiagnosticSeverity.Error, true);
}
