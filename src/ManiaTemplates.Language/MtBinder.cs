using System;
using System.Collections.Generic;
using System.Linq;

namespace ManiaTemplates.Language;

/// <summary>
/// Resolves the tags of parsed templates against the components of the project and of the referenced libraries, and checks
/// properties and slots against what the components declare. A tag resolves as C# resolves the type name in the generated
/// file: a qualified tag names its component; a simple tag is looked up in the template's namespace and the namespaces that
/// contain it, then in the namespaces of its usings and the project's global usings.
/// </summary>
internal static class MtBinder
{
    /// <param name="project">The parsed templates of the project.</param>
    /// <param name="libraries">The components of the referenced libraries.</param>
    /// <param name="rootNamespace">The namespace of the project's templates; their folders add to it.</param>
    /// <param name="globalUsings">The namespaces every template of the project uses (C# global usings).</param>
    /// <param name="resolveModel">Finds the own model type of a component; null for a type that does not exist.</param>
    public static IReadOnlyList<MtDiagnostic> Bind(IReadOnlyList<MtComponent> project, IReadOnlyList<MtComponentSignature> libraries,
        string rootNamespace = "", IReadOnlyCollection<string>? globalUsings = null, Func<MtComponent, OwnModel?>? resolveModel = null)
    {
        var bag = new DiagnosticBag();
        var catalog = new List<MtComponentSignature>();
        foreach (var component in project)
        {
            var own = component.Model is null ? null : resolveModel?.Invoke(component);
            if (component.Model is not null && own is null)
            {
                bag.Add(MtCodes.Model, $"The model type '{component.Model}' is not found.", "Write its full name or add a <using> for its namespace.", component.Position);
            }

            catalog.Add(component.SignatureIn(rootNamespace, own));
        }

        foreach (var duplicate in project.GroupBy(c => c.FullName(rootNamespace), StringComparer.OrdinalIgnoreCase).Where(static g => g.Count() > 1))
        {
            var files = string.Join(", ", duplicate.Select(static c => c.Position.File));
            foreach (var component in duplicate)
            {
                bag.Add(MtCodes.Duplicate, $"More than one template is the class {duplicate.Key}Template: {files}.", "Rename or move one of them.", component.Position);
            }
        }

        catalog.AddRange(libraries);
        var shared = globalUsings ?? Array.Empty<string>();
        foreach (var component in project.Where(static c => c.Template is not null))
        {
            new Scope(component.Namespace(rootNamespace), component.Usings.Select(static u => u.Namespace).Concat(shared), catalog, bag)
                .Walk(component.Template!.Children);
        }

        return bag.Items;
    }

    /// <summary>
    /// The components the project's templates may take from other assemblies: for every tag that no template of the project
    /// can be, the full names it would resolve to, in lookup order. A host looks these up instead of reading every assembly.
    /// </summary>
    public static IReadOnlyList<MtTagRequest> Requests(IReadOnlyList<MtComponent> project, string rootNamespace, IReadOnlyCollection<string>? globalUsings = null)
    {
        var own = new HashSet<string>(project.Select(c => c.FullName(rootNamespace)), StringComparer.Ordinal);
        var shared = globalUsings ?? Array.Empty<string>();
        var requests = new Dictionary<string, MtTagRequest>(StringComparer.Ordinal);
        foreach (var component in project.Where(static c => c.Template is not null))
        {
            var @namespace = component.Namespace(rootNamespace);
            var usings = component.Usings.Select(static u => u.Namespace).Concat(shared).Distinct().ToList();
            foreach (var tag in Tags(component.Template!.Children))
            {
                var candidates = tag.IndexOf('.') >= 0
                    ? new List<string> { tag }
                    : Chain(@namespace).Concat(usings).Select(ns => MtNames.Qualify(ns, tag)).Distinct().ToList();
                if (candidates.Any(own.Contains))
                {
                    continue;
                }

                var key = MtNames.Last(tag) + "|" + string.Join(";", candidates);
                if (!requests.ContainsKey(key))
                {
                    requests[key] = new MtTagRequest(MtNames.Last(tag), candidates);
                }
            }
        }

        return requests.Values.ToList();
    }

    private static IEnumerable<string> Chain(string @namespace)
    {
        for (var current = @namespace; ; current = MtNames.Parent(current))
        {
            yield return current;
            if (current.Length == 0)
            {
                yield break;
            }
        }
    }

    private static IEnumerable<string> Tags(IEnumerable<MtNode> nodes)
    {
        foreach (var node in nodes)
        {
            var children = node switch
            {
                MtElement element => element.Children,
                MtFragment fragment => fragment.Children,
                MtComponentUse use => use.Content.Concat(use.Fillers.SelectMany(static f => f.Children)),
                _ => Enumerable.Empty<MtNode>()
            };
            if (node is MtComponentUse found)
            {
                yield return found.Tag;
            }

            foreach (var tag in Tags(children))
            {
                yield return tag;
            }
        }
    }

    private sealed class Scope
    {
        private readonly string _namespace;
        private readonly HashSet<string> _usings;
        private readonly List<MtComponentSignature> _catalog;
        private readonly DiagnosticBag _bag;

        public Scope(string @namespace, IEnumerable<string> usings, List<MtComponentSignature> catalog, DiagnosticBag bag)
        {
            _namespace = @namespace;
            _usings = new HashSet<string>(usings, StringComparer.Ordinal);
            _catalog = catalog;
            _bag = bag;
        }

        private static string Names(IEnumerable<MtComponentSignature> components) => string.Join(", ", components.Select(static c => c.FullName));

        public void Walk(IEnumerable<MtNode> nodes)
        {
            foreach (var node in nodes)
            {
                switch (node)
                {
                    case MtElement element:
                        Walk(element.Children);
                        break;
                    case MtFragment fragment:
                        Walk(fragment.Children);
                        break;
                    case MtComponentUse use:
                        Use(use);
                        Walk(use.Content);
                        foreach (var filler in use.Fillers)
                        {
                            Walk(filler.Children);
                        }

                        break;
                }
            }
        }

        private void Use(MtComponentUse use)
        {
            var target = Resolve(use);
            if (target is null)
            {
                return;
            }

            use.Target = target;

            if (target.Model is null || target.Properties.Count > 0)
            {
                foreach (var property in use.Properties.Where(p => target.Properties.All(t => t.Name != p.Name)))
                {
                    _bag.Add(MtCodes.UnknownProperty, $"<{use.Tag}> has no property '{property.Name}'.", "Attributes that are no property are not passed on.", property.Position);
                }

                foreach (var missing in target.Properties.Where(t => t.Required && use.Properties.All(p => p.Name != t.Name)))
                {
                    _bag.Add(MtCodes.MissingProperty, $"<{use.Tag}> needs the property '{missing.Name}'.", $"Add {missing.Name}=\"...\".", use.Position);
                }
            }

            if (use.Content.Any(static n => n is not MtComment && !(n is MtText text && text.Value.IsConstant && text.Value.Text.Trim().Length == 0))
                && !target.Slots.Contains(""))
            {
                _bag.Add(MtCodes.UnknownSlot, $"<{use.Tag}> has no default slot.", "Its content would not be written.", use.Position);
            }

            foreach (var filler in use.Fillers.Where(f => !target.Slots.Contains(f.Slot) && f.Slot != "default"))
            {
                _bag.Add(MtCodes.UnknownSlot, $"<{use.Tag}> has no slot '{filler.Slot}'.", null, filler.Position);
            }
        }

        private MtComponentSignature? Resolve(MtComponentUse use)
        {
            var tag = use.Tag;
            if (tag.IndexOf('.') >= 0)
            {
                var named = _catalog.FirstOrDefault(c => c.FullName == tag);
                if (named is null)
                {
                    _bag.Add(MtCodes.Unresolved, $"There is no component <{tag}>.", null, use.Position);
                }

                return named;
            }

            for (var @namespace = _namespace; ; @namespace = MtNames.Parent(@namespace))
            {
                var name = MtNames.Qualify(@namespace, tag);
                var found = _catalog.FirstOrDefault(c => c.FullName == name);
                if (found is not null)
                {
                    return found;
                }

                if (@namespace.Length == 0)
                {
                    break;
                }
            }

            var used = _catalog.Where(c => c.Name == tag && _usings.Contains(MtNames.NamespaceOf(c.FullName))).ToList();
            if (used.Count == 1)
            {
                return used[0];
            }

            if (used.Count > 1)
            {
                _bag.Add(MtCodes.Ambiguous, $"<{tag}> names more than one component: {Names(used)}.", "Write the qualified tag.", use.Position);
                return null;
            }

            var elsewhere = _catalog.Where(c => c.Name == tag).ToList();
            _bag.Add(MtCodes.Unresolved, $"There is no component <{tag}> in scope.",
                elsewhere.Count == 0
                    ? "A lowercase tag is written as an element."
                    : $"Add <using namespace=\"{MtNames.NamespaceOf(elsewhere[0].FullName)}\"/> or write <{elsewhere[0].FullName}>.",
                use.Position);
            return null;
        }
    }
}
