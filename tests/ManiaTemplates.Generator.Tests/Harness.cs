using System.Collections.Immutable;
using System.Reflection;
using FluentAssertions;
using ManiaTemplates.Generator;
using ManiaTemplates.Runtime;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace ManiaTemplates.Generator.Tests;

/// <summary>Runs the generator on templates, compiles the result with a driver and runs it.</summary>
internal static class Harness
{
    private const string Project = "/project/";

    // The assemblies the tests compiled, found by name when another one compiled against them runs
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Assembly> _loaded = new();

    static Harness() => System.Runtime.Loader.AssemblyLoadContext.Default.Resolving += static (_, name) => _loaded.GetValueOrDefault(name.Name!);

    internal static readonly MetadataReference[] References =
        [.. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Append(typeof(ManialinkWriter).Assembly.Location)
            .Select(static p => MetadataReference.CreateFromFile(p))];

    public sealed record Outcome(string? Xml, IReadOnlyList<Diagnostic> Diagnostics, IReadOnlyDictionary<string, string> Sources, byte[]? Image = null);

    /// <param name="driver">C# that defines <c>Driver.Run()</c>, returning the XML; the templates are in the namespace <c>Demo</c>.</param>
    /// <param name="files">Templates and scripts as paths relative to the project and their text.</param>
    public static Outcome Run(string driver, params (string Path, string Text)[] files) => Run(driver, new Settings(), files);

    /// <summary>The templates compiled as a component library; what a consumer references.</summary>
    public static MetadataReference Library(string @namespace, params (string Path, string Text)[] files)
    {
        var outcome = Run("public static class LibraryDriver { public static string Run() => \"\"; }", new Settings(@namespace, true), files);
        outcome.Diagnostics.Should().BeEmpty(string.Join("\n", outcome.Diagnostics) + "\n" + string.Join("\n", outcome.Sources.Values));
        return MetadataReference.CreateFromImage(outcome.Image!);
    }

    public sealed record Settings(string Namespace = "Demo", bool Public = false, MetadataReference[]? References = null, IReadOnlyDictionary<string, string>? Properties = null,
        string[]? GlobalUsings = null);

    public static Outcome Run(string driver, Settings settings, params (string Path, string Text)[] files)
    {
        var compilation = CSharpCompilation.Create("Demo" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText("global using System; global using System.Collections.Generic; global using System.Linq; global using System.Threading;" + string.Concat((settings.GlobalUsings ?? []).Select(static u => $" global using {u};")), path: "Usings.cs"),
             CSharpSyntaxTree.ParseText($"using {settings.Namespace}; using ManiaTemplates.Runtime;\n" + driver, path: "Driver.cs")],
            [.. References, .. settings.References ?? []], new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        var texts = files.Select(static f => (AdditionalText)new Text(Project + f.Path, f.Text)).ToImmutableArray();
        var generatorDriver = CSharpGeneratorDriver.Create([new ManiaTemplatesGenerator().AsSourceGenerator()], texts, optionsProvider: new Options(settings.Namespace, settings.Public, settings.Properties));
        var run = generatorDriver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var generatorDiagnostics);

        var sources = run.GetRunResult().Results.SelectMany(static r => r.GeneratedSources).ToDictionary(static s => s.HintName, static s => s.SourceText.ToString());
        var diagnostics = generatorDiagnostics.Concat(output.GetDiagnostics()).Where(static d => d.Severity == DiagnosticSeverity.Error).ToList();
        if (diagnostics.Count > 0)
        {
            return new Outcome(null, diagnostics, sources);
        }

        using var stream = new MemoryStream();
        var emitted = output.Emit(stream);
        if (!emitted.Success)
        {
            return new Outcome(null, emitted.Diagnostics.Where(static d => d.Severity == DiagnosticSeverity.Error).ToList(), sources);
        }

        var image = stream.ToArray();
        var assembly = Assembly.Load(image);
        _loaded[assembly.GetName().Name!] = assembly;
        var xml = (string)(assembly.GetType("Driver") ?? assembly.GetType("LibraryDriver"))!.GetMethod("Run")!.Invoke(null, BindingFlags.DoNotWrapExceptions, null, null, null)!;
        return new Outcome(xml, [], sources, image);
    }

    internal sealed class Text(string path, string text) : AdditionalText
    {
        public override string Path => path;

        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }

    internal sealed class Options(string @namespace, bool isPublic, IReadOnlyDictionary<string, string>? properties) : AnalyzerConfigOptionsProvider
    {
        private readonly Global _global = new(@namespace, isPublic, properties);

        public override AnalyzerConfigOptions GlobalOptions => _global;

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _global;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _global;

        private sealed class Global(string @namespace, bool isPublic, IReadOnlyDictionary<string, string>? properties) : AnalyzerConfigOptions
        {
            private readonly Dictionary<string, string> _values = new()
            {
                ["build_property.RootNamespace"] = @namespace,
                ["build_property.ManiaTemplatesPublic"] = isPublic ? "true" : "false",
                ["build_property.ProjectDir"] = Project
            };

            public override bool TryGetValue(string key, out string value) =>
                properties is not null && properties.TryGetValue(key, out value!) || _values.TryGetValue(key, out value!);
        }
    }
}
