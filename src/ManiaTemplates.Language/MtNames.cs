using System.Linq;

namespace ManiaTemplates.Language;

/// <summary>
/// The C# names of templates. A template is the class <c>&lt;namespace&gt;.&lt;Name&gt;Template</c>; its namespace is the root
/// namespace and its folders, and its key is the folders and the name joined by dots.
/// </summary>
internal static class MtNames
{
    /// <summary>The namespace of the template with <paramref name="key"/>.</summary>
    public static string Namespace(string key, string rootNamespace)
    {
        var segments = key.Split('.');
        return string.Join(".", new[] { rootNamespace }.Concat(segments.Take(segments.Length - 1)).Where(static s => s.Length > 0));
    }

    /// <summary><paramref name="name"/> in <paramref name="namespace"/>; the name alone in the global namespace.</summary>
    public static string Qualify(string @namespace, string name) => @namespace.Length == 0 ? name : @namespace + "." + name;

    /// <summary>The namespace that contains <paramref name="namespace"/>; empty for the global namespace.</summary>
    public static string Parent(string @namespace)
    {
        var dot = @namespace.LastIndexOf('.');
        return dot < 0 ? "" : @namespace.Substring(0, dot);
    }

    /// <summary>The namespace of a component's full name.</summary>
    public static string NamespaceOf(string fullName) => Parent(fullName);

    /// <summary>The name of the class that writes the template with <paramref name="key"/>, with its namespace.</summary>
    public static string TemplateType(string key, string rootNamespace) => Qualify(Namespace(key, rootNamespace), Last(key)) + "Template";

    /// <summary>The last segment of a dotted name.</summary>
    public static string Last(string dotted) => dotted.Substring(dotted.LastIndexOf('.') + 1);
}
