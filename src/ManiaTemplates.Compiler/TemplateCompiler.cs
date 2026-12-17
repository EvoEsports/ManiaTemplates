using System.Reflection;
using System.Reflection.Metadata;
using System.Runtime.Loader;
using ManiaTemplates.CodeGen;
using ManiaTemplates.Language;
using ManiaTemplates.Runtime;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ManiaTemplates.Compiler;

/// <param name="References">Assemblies whose types and components the templates use. Only these and the runtime are referenced.</param>
/// <param name="RootNamespace">The namespace of the compiled templates; the folders of a path add to it.</param>
/// <param name="Resources">Script resources by path relative to the project, as <c>Folder/Name.ms</c>.</param>
/// <param name="ScriptPrefix">Put before the names of script variables and custom events that are shared between manialinks; derived from the root namespace when empty.</param>
/// <param name="Usings">Namespaces every template uses, for expressions and tags; the ones of an implicit-usings project when null.</param>
public sealed record CompileOptions(IReadOnlyList<Assembly>? References = null, string RootNamespace = "ManiaTemplates.Compiled",
    IReadOnlyDictionary<string, string>? Resources = null, string ScriptPrefix = "", IReadOnlyList<string>? Usings = null);

/// <summary>
/// Compiles templates given as strings: the same language front end and emitter as the build-time generator, then Roslyn, into the
/// load context the caller supplies. The result keeps only a weak reference to the compiled assembly, so unloading the context
/// frees the templates.
/// </summary>
public static class TemplateCompiler
{
    private static readonly string[] _defaultUsings = ["System", "System.Collections.Generic", "System.IO", "System.Linq", "System.Threading", "System.Threading.Tasks"];

    // The framework assemblies a template may use besides what the caller names: no scan of everything that is loaded
    private static readonly string[] _framework =
    [
        "System.Private.CoreLib", "System.Runtime", "System.Collections", "System.Linq", "System.Threading", "System.Threading.Tasks", "System.Memory"
    ];

    /// <summary>Compiles <paramref name="sources"/> into an assembly loaded into <paramref name="loadContext"/>.</summary>
    public static CompiledTemplates Compile(IReadOnlyList<MtSource> sources, CompileOptions options, AssemblyLoadContext loadContext, CancellationToken cancellationToken = default)
    {
        var diagnostics = new List<MtDiagnostic>();
        var components = new List<MtComponent>();
        foreach (var source in sources)
        {
            var parsed = MtParser.Parse(source);
            diagnostics.AddRange(parsed.Diagnostics);
            if (parsed.Component is not null && parsed.Diagnostics.Count == 0)
            {
                components.Add(parsed.Component);
            }
        }

        // The compilation without the templates first: the components and model types they name are looked up in it, as the
        // generator does, and the templates are added once they are emitted
        var usings = options.Usings ?? _defaultUsings;
        var assemblies = (options.References ?? []).Append(typeof(ManialinkWriter).Assembly).Distinct().ToList();
        var compilation = CSharpCompilation.Create("ManiaTemplates.Compiled." + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(string.Concat(usings.Select(static u => $"global using {u};\n")), cancellationToken: cancellationToken)], References(assemblies),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var lookup = LibraryLookup.Run(compilation, LookupRequest.For(components, options.RootNamespace, usings));
        OwnModel? ResolveModel(MtComponent component) => lookup.ModelOf(component, options.RootNamespace);

        diagnostics.AddRange(MtBinder.Bind(components, lookup.Components, options.RootNamespace, usings, ResolveModel));
        if (diagnostics.Count > 0)
        {
            return new CompiledTemplates(diagnostics, [], null, options.RootNamespace);
        }

        var emitOptions = new EmitOptions(options.RootNamespace, Public: true, ReadResource: (path, resource) => ReadResource(options, path, resource),
            ScriptPrefix: options.ScriptPrefix.Length > 0 ? options.ScriptPrefix : EmitOptions.DefaultScriptPrefix(options.RootNamespace),
            DataBridge: true, ResolveModel: ResolveModel);
        var trees = new List<SyntaxTree>();
        foreach (var component in components)
        {
            var emitted = CodeEmitter.Emit(component, emitOptions);
            diagnostics.AddRange(emitted.Diagnostics);
            if (emitted.Source is not null)
            {
                trees.Add(CSharpSyntaxTree.ParseText(emitted.Source, new CSharpParseOptions(LanguageVersion.Latest), component.FullName(options.RootNamespace) + "Template.g.cs", cancellationToken: cancellationToken));
            }
        }

        if (diagnostics.Count > 0)
        {
            return new CompiledTemplates(diagnostics, [], null, options.RootNamespace);
        }

        compilation = compilation.AddSyntaxTrees(trees);
        using var stream = new MemoryStream();
        var emit = compilation.Emit(stream, cancellationToken: cancellationToken);
        if (!emit.Success)
        {
            foreach (var diagnostic in emit.Diagnostics.Where(static d => d.Severity == DiagnosticSeverity.Error))
            {
                var span = diagnostic.Location.GetMappedLineSpan();
                diagnostics.Add(new MtDiagnostic(diagnostic.Id, diagnostic.GetMessage(), null,
                    new MtPosition(span.Path, span.StartLinePosition.Line + 1, span.StartLinePosition.Character + 1)));
            }

            return new CompiledTemplates(diagnostics, [], null, options.RootNamespace);
        }

        stream.Position = 0;
        var assembly = loadContext.LoadFromStream(stream);
        return new CompiledTemplates([], components.Select(static c => c.Key).ToList(), assembly, options.RootNamespace);
    }

    private static string? ReadResource(CompileOptions options, string templatePath, string resource)
    {
        var directory = Path.GetDirectoryName(templatePath.Replace('\\', '/')) ?? "";
        var path = Path.Combine(directory, resource).Replace('\\', '/').TrimStart('/');
        return options.Resources is not null && options.Resources.TryGetValue(path, out var text) ? text : null;
    }

    private static List<MetadataReference> References(IEnumerable<Assembly> assemblies)
    {
        var all = _framework.Select(static n => Assembly.Load(n)).Concat(assemblies).Distinct();
        return [.. all.Select(Reference)];
    }

    /// <summary>A reference to a loaded assembly: its file, or its metadata in memory when it came from a stream.</summary>
    private static unsafe MetadataReference Reference(Assembly assembly)
    {
        if (assembly.Location.Length > 0)
        {
            return MetadataReference.CreateFromFile(assembly.Location);
        }

        if (!assembly.TryGetRawMetadata(out var blob, out var length))
        {
            throw new InvalidOperationException($"The metadata of {assembly.GetName().Name} can't be read.");
        }

        return AssemblyMetadata.Create(ModuleMetadata.CreateFromMetadata((IntPtr)blob, length)).GetReference();
    }
}
