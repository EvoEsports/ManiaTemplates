using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace ManiaTemplates.Language;

/// <summary>What the templates ask of the compilation: the full names their tags may be and their own model types.</summary>
internal sealed record LookupRequest(EquatableArray<TagLookup> Tags, EquatableArray<ModelLookup> Models)
{
    /// <summary>What <paramref name="project"/> needs from other assemblies, by the rules of <see cref="MtBinder"/>.</summary>
    public static LookupRequest For(IReadOnlyList<MtComponent> project, string rootNamespace, IReadOnlyCollection<string> globalUsings)
    {
        var tags = MtBinder.Requests(project, rootNamespace, globalUsings)
            .Select(static r => new TagLookup(r.Name, new EquatableArray<string>(r.FullNames))).ToList();
        var models = project.Where(static c => c.Model is not null)
            .Select(c => new ModelLookup(c.FullName(rootNamespace), c.Model!, new EquatableArray<string>(c.Usings.Select(static u => u.Namespace).ToList()))).ToList();
        return new LookupRequest(new EquatableArray<TagLookup>(tags), new EquatableArray<ModelLookup>(models));
    }
}

/// <summary>A tag's name and the full names it may be, in lookup order.</summary>
internal sealed record TagLookup(string Name, EquatableArray<string> FullNames);

/// <summary>The own model type of a component (<c>&lt;component model&gt;</c>) and the namespaces the component uses.</summary>
internal sealed record ModelLookup(string Component, string Model, EquatableArray<string> Usings);

/// <summary>
/// Finds the components of other assemblies and the own model types the templates name, by looking up each name in the
/// compilation; the generator and the run-time compiler both use it. Only when a tag is found nowhere are the assemblies that use ManiaTemplates read, for the hint of the error.
/// The result is compared by its content, so the templates are emitted again only when something they use changed.
/// </summary>
internal sealed class LibraryLookup : IEquatable<LibraryLookup>
{
    private const string Marker = "ManiaTemplates.Runtime.MtComponentAttribute";
    private const string Interface = "ManiaTemplates.Runtime.IManialinkTemplate<TModel>";
    private const string Runtime = "ManiaTemplates.Runtime";

    private readonly string _identity;

    private LibraryLookup(IReadOnlyList<MtComponentSignature> components, IReadOnlyDictionary<string, OwnModel> models)
    {
        Components = components;
        Models = models;
        _identity = string.Join("\n", components.Select(static c => $"{c.FullName}|{c.ClrType}|{c.ModelClrType}|{Members(c.Properties)}|{string.Join(",", c.Slots)}"))
            + "\n--\n" + string.Join("\n", models.OrderBy(static m => m.Key, StringComparer.Ordinal).Select(static m => $"{m.Key}|{m.Value.ClrType}|{Members(m.Value.Members)}"));
    }

    /// <summary>The own model type of <paramref name="component"/>, if it names one that was found.</summary>
    public OwnModel? ModelOf(MtComponent component, string rootNamespace) =>
        Models.TryGetValue(component.FullName(rootNamespace), out var model) ? model : null;

    /// <summary>The components found for the tags.</summary>
    public IReadOnlyList<MtComponentSignature> Components { get; }

    /// <summary>The own model types found, by the full name of their component.</summary>
    public IReadOnlyDictionary<string, OwnModel> Models { get; }

    public static LibraryLookup Run(Compilation compilation, LookupRequest request)
    {
        var components = new Dictionary<string, MtComponentSignature>(StringComparer.Ordinal);
        var missing = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tag in request.Tags)
        {
            var found = false;
            foreach (var name in tag.FullNames)
            {
                if (compilation.GetTypeByMetadataName(name + "Template") is { } type && Signature(type) is { } signature)
                {
                    components[signature.FullName] = signature;
                    found = true;
                }
            }

            if (!found)
            {
                missing.Add(tag.Name);
            }
        }

        // Only for the error's hint: where else a component of that name is
        if (missing.Count > 0)
        {
            foreach (var signature in ComponentAssemblies(compilation).SelectMany(static a => Types(a.GlobalNamespace)).Select(Signature))
            {
                if (signature is not null && missing.Contains(signature.Name))
                {
                    components[signature.FullName] = signature;
                }
            }
        }

        var models = new Dictionary<string, OwnModel>(StringComparer.Ordinal);
        foreach (var model in request.Models)
        {
            var type = new[] { model.Model }.Concat(model.Usings.Select(u => u + "." + model.Model)).Select(compilation.GetTypeByMetadataName)
                .FirstOrDefault(static t => t is not null);
            if (type is not null)
            {
                models[model.Component] = new OwnModel("global::" + type.ToDisplayString(), Properties(type));
            }
        }

        return new LibraryLookup(components.Values.OrderBy(static c => c.FullName, StringComparer.Ordinal).ToList(), models);
    }

    public bool Equals(LibraryLookup? other) => other is not null && _identity == other._identity;

    public override bool Equals(object? obj) => Equals(obj as LibraryLookup);

    public override int GetHashCode() => _identity.GetHashCode();

    private static string Members(IEnumerable<MtPropertySignature> members) => string.Join(",", members.Select(static p => $"{p.Name}:{p.Type}:{p.Required}"));

    private static IEnumerable<IAssemblySymbol> ComponentAssemblies(Compilation compilation) =>
        compilation.SourceModule.ReferencedAssemblySymbols.Where(static a => a.Modules.Any(static m => m.ReferencedAssemblies.Any(static r => r.Name == Runtime)));

    private static List<MtPropertySignature> Properties(ITypeSymbol model) =>
        model.GetMembers().OfType<IPropertySymbol>().Where(static p => p.DeclaredAccessibility == Accessibility.Public && !p.IsStatic && p.SetMethod is { DeclaredAccessibility: Accessibility.Public })
            .Select(static p => new MtPropertySignature(p.Name, p.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat), p.IsRequired)).ToList();

    private static IEnumerable<INamedTypeSymbol> Types(INamespaceSymbol @namespace)
    {
        foreach (var type in @namespace.GetTypeMembers())
        {
            yield return type;
        }

        foreach (var type in @namespace.GetNamespaceMembers().SelectMany(Types))
        {
            yield return type;
        }
    }

    private static MtComponentSignature? Signature(INamedTypeSymbol type)
    {
        if (type.DeclaredAccessibility != Accessibility.Public || !type.Name.EndsWith("Template", StringComparison.Ordinal)
            || !type.GetAttributes().Any(static a => a.AttributeClass?.ToDisplayString() == Marker))
        {
            return null;
        }

        var template = type.AllInterfaces.FirstOrDefault(static i => i.OriginalDefinition.ToDisplayString() == Interface);
        if (template is null)
        {
            return null;
        }

        var model = template.TypeArguments[0];
        var name = type.Name.Substring(0, type.Name.Length - "Template".Length);
        var slots = type.GetTypeMembers("Slots").FirstOrDefault()?.GetMembers().OfType<IFieldSymbol>()
            .Select(static f => f.Name == "__default" ? "" : f.Name).ToList() ?? new List<string>();

        return new MtComponentSignature(type.ContainingNamespace.ToDisplayString() + "." + name, name, null, Properties(model), slots,
            "global::" + type.ToDisplayString(), "global::" + model.ToDisplayString());
    }
}
