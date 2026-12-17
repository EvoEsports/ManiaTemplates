using System.Collections.Immutable;
using FluentAssertions;
using ManiaTemplates.Language;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ManiaTemplates.Generator.Tests;

/// <summary>What the generator does again after an edit, and how its diagnostics are described.</summary>
public class IncrementalTests
{
    private static CSharpCompilation Compilation(params string[] sources) =>
        CSharpCompilation.Create("Demo", sources.Select(static s => CSharpSyntaxTree.ParseText(s)), Harness.References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

    private static GeneratorDriver Driver(params (string Path, string Text)[] files) =>
        CSharpGeneratorDriver.Create([new ManiaTemplatesGenerator().AsSourceGenerator()],
            files.Select(static f => (AdditionalText)new Harness.Text("/project/" + f.Path, f.Text)).ToImmutableArray(),
            optionsProvider: new Harness.Options("Demo", false, null),
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

    [Fact]
    public void An_Edit_Of_Unrelated_CSharp_Emits_Nothing_Again()
    {
        var driver = Driver(("Main.mt", "<component><property type=\"int\" name=\"n\"/><template><label text=\"{{ n }}\"/></template></component>"));
        driver = driver.RunGenerators(Compilation("public class A {}"));

        var result = driver.RunGenerators(Compilation("public class A { public int B; }")).GetRunResult().Results.Single();

        result.TrackedSteps[ManiaTemplatesGenerator.Steps.Parse].SelectMany(static s => s.Outputs).Select(static o => o.Reason)
            .Should().AllSatisfy(static r => r.Should().Be(IncrementalStepRunReason.Cached));
        result.TrackedSteps[ManiaTemplatesGenerator.Steps.Lookup].SelectMany(static s => s.Outputs).Select(static o => o.Reason)
            .Should().AllSatisfy(static r => r.Should().Be(IncrementalStepRunReason.Unchanged));
        result.TrackedOutputSteps.SelectMany(static s => s.Value).SelectMany(static s => s.Outputs).Select(static o => o.Reason)
            .Should().AllSatisfy(static r => r.Should().Be(IncrementalStepRunReason.Cached));
    }

    [Fact]
    public void An_Edited_Template_Is_Parsed_Again_And_The_Others_Are_Not()
    {
        var main = new Harness.Text("/project/Main.mt", "<component><template><label/></template></component>");
        var card = new Harness.Text("/project/Card.mt", "<component><template><quad/></template></component>");
        var first = CSharpGeneratorDriver.Create([new ManiaTemplatesGenerator().AsSourceGenerator()], [main, card],
            optionsProvider: new Harness.Options("Demo", false, null),
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true)).RunGenerators(Compilation());
        var edited = first.ReplaceAdditionalText(main, new Harness.Text("/project/Main.mt", "<component><template><frame/></template></component>"));

        var reasons = edited.RunGenerators(Compilation()).GetRunResult().Results.Single().TrackedSteps[ManiaTemplatesGenerator.Steps.Parse]
            .SelectMany(static s => s.Outputs).Select(static o => o.Reason).ToList();

        reasons.Should().BeEquivalentTo([IncrementalStepRunReason.Cached, IncrementalStepRunReason.Modified]);
    }

    [Fact]
    public void A_Warning_In_The_Authors_Expression_Is_Reported_In_The_Template_And_None_From_The_Generated_Code()
    {
        static IReadOnlyList<Diagnostic> Warnings(string template)
        {
            var compilation = CSharpCompilation.Create("Demo", [], Harness.References,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
            Driver(("Main.mt", template)).RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
            return [.. output.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Warning)];
        }

        var nullable = Warnings("<component><property type=\"string?\" name=\"name\"/><template>\n<label text=\"{{ name.Length }}\"/></template></component>");
        var clean = Warnings("<component><property type=\"string?\" name=\"name\"/><template>\n<label text=\"{{ name?.Length }}\"/></template></component>");

        nullable.Should().ContainSingle().Which.Should().Match<Diagnostic>(static d =>
            d.Id == "CS8602" && d.Location.GetMappedLineSpan().Path == "/project/Main.mt" && d.Location.GetMappedLineSpan().StartLinePosition.Line == 1);
        clean.Should().BeEmpty();
    }

    [Fact]
    public void Every_Code_Has_One_Descriptor_With_Its_Own_Title()
    {
        var codes = typeof(MtCodes).GetFields().Select(static f => (string)f.GetRawConstantValue()!).ToList();

        codes.Should().OnlyContain(static code => TemplateDiagnostics.For(code).Id == code);
        TemplateDiagnostics.All.Select(static d => d.Title.ToString()).Should().OnlyHaveUniqueItems();
        TemplateDiagnostics.All.Select(static d => d.Id).Should().BeEquivalentTo(codes);
    }
}
