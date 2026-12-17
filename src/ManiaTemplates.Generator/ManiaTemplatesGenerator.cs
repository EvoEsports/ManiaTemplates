using System.Collections.Generic;
using System.Linq;
using ManiaTemplates.CodeGen;
using ManiaTemplates.Language;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace ManiaTemplates.Generator;

/// <summary>
/// Turns the <c>.mt</c> files of a project into C#: one class and one model per template, in <c>RootNamespace</c> and the
/// template's folders. A <c>.ms</c> file next to a template is a script resource. The project's C# global usings are in scope
/// for every template's tags. Errors of a template are reported at its place in the file.
/// </summary>
/// <remarks>
/// Every step passes on values compared by content: a template is parsed again only when its file changed, and the
/// compilation is only asked for the names the templates use, so an edit of unrelated C# emits nothing again.
/// </remarks>
[Generator]
public sealed class ManiaTemplatesGenerator : IIncrementalGenerator
{
    /// <summary>The names of the pipeline's steps, for tests of what is cached.</summary>
    internal static class Steps
    {
        public const string Options = "ManiaTemplates.Options";
        public const string Parse = "ManiaTemplates.Parse";
        public const string Resources = "ManiaTemplates.Resources";
        public const string GlobalUsings = "ManiaTemplates.GlobalUsings";
        public const string Request = "ManiaTemplates.Request";
        public const string Lookup = "ManiaTemplates.Lookup";
    }

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var options = context.AnalyzerConfigOptionsProvider.Select(static (o, _) =>
        {
            o.GlobalOptions.TryGetValue("build_property.RootNamespace", out var root);
            o.GlobalOptions.TryGetValue("build_property.ManiaTemplatesPublic", out var isPublic);
            o.GlobalOptions.TryGetValue("build_property.ProjectDir", out var directory);
            o.GlobalOptions.TryGetValue("build_property.ManiaTemplatesScriptPrefix", out var prefix);
            var @namespace = string.IsNullOrWhiteSpace(root) ? "ManiaTemplates.Generated" : root!.Trim();
            return new GeneratorOptions(@namespace, string.Equals(isPublic, "true", System.StringComparison.OrdinalIgnoreCase), Normalize(directory ?? ""),
                string.IsNullOrWhiteSpace(prefix) ? EmitOptions.DefaultScriptPrefix(@namespace) : prefix!.Trim());
        }).WithTrackingName(Steps.Options);

        var templates = context.AdditionalTextsProvider
            .Where(static f => f.Path.EndsWith(".mt", System.StringComparison.OrdinalIgnoreCase))
            .Select(static (f, token) => (Path: Normalize(f.Path), Text: f.GetText(token)?.ToString() ?? ""))
            .Combine(options.Select(static (o, _) => o.ProjectDirectory))
            .Select(static (input, _) => ParsedTemplate.Parse(input.Left.Path, RelativePath(input.Left.Path, input.Right), input.Left.Text))
            .WithTrackingName(Steps.Parse)
            .Collect()
            .Select(static (all, _) => new EquatableArray<ParsedTemplate>(all.OrderBy(static t => t.Path, System.StringComparer.Ordinal).ToList()));

        var resources = context.AdditionalTextsProvider
            .Where(static f => f.Path.EndsWith(".ms", System.StringComparison.OrdinalIgnoreCase))
            .Select(static (f, token) => new Resource(Normalize(f.Path), f.GetText(token)?.ToString() ?? ""))
            .Collect()
            .Select(static (all, _) => new EquatableArray<Resource>(all.OrderBy(static r => r.Path, System.StringComparer.Ordinal).ToList()))
            .WithTrackingName(Steps.Resources);

        // global using X; (also the ones MSBuild writes for <Using Include="X"/>), without aliases and static usings
        var globalUsings = context.SyntaxProvider.CreateSyntaxProvider(
                static (node, _) => node is UsingDirectiveSyntax { GlobalKeyword.RawKind: not 0, Alias: null, StaticKeyword.RawKind: 0, Name: not null },
                static (syntax, _) => ((UsingDirectiveSyntax)syntax.Node).Name!.ToString().Replace("global::", ""))
            .Collect()
            .Select(static (names, _) => new EquatableArray<string>(names.Distinct().OrderBy(static n => n, System.StringComparer.Ordinal).ToList()))
            .WithTrackingName(Steps.GlobalUsings);

        var request = templates.Combine(options).Combine(globalUsings)
            .Select(static (input, _) => LookupRequest.For(input.Left.Left.Select(static t => t.Component).Where(static c => c is not null).Select(static c => c!).ToList(),
                input.Left.Right.Namespace, input.Right))
            .WithTrackingName(Steps.Request);

        // The only step that sees the compilation: it runs on every edit, but looks up only the requested names
        var lookup = context.CompilationProvider.Combine(request)
            .Select(static (input, _) => LibraryLookup.Run(input.Left, input.Right))
            .WithTrackingName(Steps.Lookup);

        context.RegisterSourceOutput(templates.Combine(resources).Combine(options).Combine(globalUsings).Combine(lookup),
            static (production, input) => Generate(production, input.Left.Left.Left.Left, input.Left.Left.Left.Right, input.Left.Left.Right, input.Left.Right, input.Right));
    }

    private static void Generate(SourceProductionContext production, EquatableArray<ParsedTemplate> templates, EquatableArray<Resource> resources,
        GeneratorOptions options, EquatableArray<string> globalUsings, LibraryLookup lookup)
    {
        var byRelative = templates.ToDictionary(static t => t.RelativePath, System.StringComparer.Ordinal);
        var scripts = resources.ToDictionary(static r => r.Path, static r => r.Text, System.StringComparer.Ordinal);

        var components = new List<MtComponent>();
        foreach (var template in templates)
        {
            Report(production, template.Diagnostics, template.Path);
            if (template.Component is not null && template.Diagnostics.Count == 0)
            {
                components.Add(template.Component);
            }
        }

        OwnModel? ResolveModel(MtComponent component) => lookup.ModelOf(component, options.Namespace);

        var failed = new HashSet<string>(System.StringComparer.Ordinal);
        foreach (var diagnostic in MtBinder.Bind(components, lookup.Components, options.Namespace, globalUsings, ResolveModel))
        {
            failed.Add(diagnostic.Position.File);
            Report(production, new[] { diagnostic }, byRelative[diagnostic.Position.File].Path);
        }

        var emitOptions = new EmitOptions(options.Namespace, options.Public, (templatePath, resource) =>
        {
            var directory = System.IO.Path.GetDirectoryName(byRelative[templatePath].Path) ?? "";
            return scripts.TryGetValue(Normalize(System.IO.Path.Combine(directory, resource)), out var text) ? text : null;
        }, relative => byRelative[relative].Path, options.ScriptPrefix, ResolveModel: ResolveModel);

        foreach (var component in components.Where(c => !failed.Contains(c.Position.File)))
        {
            var path = byRelative[component.Position.File].Path;
            var emitted = CodeEmitter.Emit(component, emitOptions);
            Report(production, emitted.Diagnostics, path);
            if (emitted.Source is not null && emitted.Diagnostics.Count == 0)
            {
                production.AddSource(component.FullName(options.Namespace) + "Template.mt.g.cs", Microsoft.CodeAnalysis.Text.SourceText.From(emitted.Source, System.Text.Encoding.UTF8));
            }
        }
    }

    private static void Report(SourceProductionContext production, IEnumerable<MtDiagnostic> diagnostics, string path)
    {
        foreach (var diagnostic in diagnostics)
        {
            var position = new LinePosition(System.Math.Max(0, diagnostic.Position.Line - 1), System.Math.Max(0, diagnostic.Position.Column - 1));
            var location = Location.Create(path, TextSpan.FromBounds(0, 0), new LinePositionSpan(position, position));
            production.ReportDiagnostic(Diagnostic.Create(TemplateDiagnostics.For(diagnostic.Code), location,
                diagnostic.Hint is null ? diagnostic.Message : diagnostic.Message + " " + diagnostic.Hint));
        }
    }

    private static string Normalize(string path) => path.Replace('\\', '/');

    private static string RelativePath(string path, string projectDirectory) =>
        projectDirectory.Length > 0 && path.StartsWith(projectDirectory, System.StringComparison.OrdinalIgnoreCase) ? path.Substring(projectDirectory.Length).TrimStart('/') : path;

    private sealed record GeneratorOptions(string Namespace, bool Public, string ProjectDirectory, string ScriptPrefix);

    private sealed record Resource(string Path, string Text);

    /// <summary>A parsed template, compared by its file, so it is parsed again only when the file changed.</summary>
    private sealed class ParsedTemplate : System.IEquatable<ParsedTemplate>
    {
        private ParsedTemplate(string path, string relativePath, string text, MtParseResult result)
        {
            Path = path;
            RelativePath = relativePath;
            Text = text;
            Component = result.Component;
            Diagnostics = result.Diagnostics;
        }

        public string Path { get; }

        public string RelativePath { get; }

        public string Text { get; }

        public MtComponent? Component { get; }

        public IReadOnlyList<MtDiagnostic> Diagnostics { get; }

        public static ParsedTemplate Parse(string path, string relativePath, string text) =>
            new(path, relativePath, text, MtParser.Parse(new MtSource(relativePath, text)));

        public bool Equals(ParsedTemplate? other) => other is not null && Path == other.Path && RelativePath == other.RelativePath && Text == other.Text;

        public override bool Equals(object? obj) => Equals(obj as ParsedTemplate);

        public override int GetHashCode() => (Path.GetHashCode() * 31) + Text.GetHashCode();
    }
}
