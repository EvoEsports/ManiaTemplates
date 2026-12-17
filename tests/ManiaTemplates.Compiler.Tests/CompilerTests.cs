using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using FluentAssertions;
using ManiaTemplates.Language;
using ManiaTemplates.Runtime;

namespace ManiaTemplates.Compiler.Tests;

public class CompilerTests
{
    private static CompiledTemplates Compile(AssemblyLoadContext context, params (string Path, string Text)[] templates) =>
        TemplateCompiler.Compile(templates.Select(static t => new MtSource(t.Path, t.Text)).ToList(), new CompileOptions(), context);

    private static CompiledTemplates Compile(params (string Path, string Text)[] templates) => Compile(AssemblyLoadContext.Default, templates);

    private static Dictionary<string, object?> Data(params (string, object?)[] values) => values.ToDictionary(static v => v.Item1, static v => v.Item2);

    [Fact]
    public void A_Template_Given_As_A_String_Renders_With_The_Values_Of_A_Dictionary()
    {
        var result = Compile(("Splits.mt", """
            <component>
                <property type="string" name="title"/>
                <property type="int" name="count" default="3"/>
                <property type="double" name="w" default="1.5"/>
                <property type="List&lt;int&gt;" name="rows" default="new()"/>
                <template layer="Top">
                    <frame size="{{ w }} 2"><label text="{{ title }}: {{ count }}"/><label foreach="var r in rows" text="{{ r }}"/></frame>
                </template>
            </component>
            """));

        result.Diagnostics.Should().BeEmpty();
        var output = result.Render("Splits", Data(("title", "A$b"), ("count", 5L), ("w", 2), ("rows", new List<int> { 1, 2 })));

        output.Xml.Should().Be("""<manialink version="3" name="Splits" layer="Top"><frame size="2 2"><label text="A$$b: 5" /><label text="1" /><label text="2" /></frame></manialink>""");
        result.Render("Splits", Data(("title", "x"))).Xml.Should().Contain("size=\"1.5 2\"").And.Contain("text=\"x: 3\"");
    }

    [Fact]
    public void A_Missing_Or_Mismatched_Value_Is_An_Error_Of_The_Caller()
    {
        var result = Compile(("Main.mt", """<component><property type="int" name="n"/><template><label text="{{ n }}"/></template></component>"""));

        result.Invoking(static r => r.Render("Main", Data())).Should().Throw<ArgumentException>().WithMessage("*'n'*");
        result.Invoking(static r => r.Render("Main", Data(("n", "many")))).Should().Throw<InvalidCastException>();
        result.Invoking(static r => r.Render("Other", Data(("n", 1)))).Should().Throw<KeyNotFoundException>();
    }

    [Fact]
    public void Templates_Of_One_Compile_Use_Each_Other_With_Slots_And_Folders()
    {
        var result = Compile(
            ("Main.mt", """<component><using namespace="ManiaTemplates.Compiled.Cards"/><property type="string" name="who"/><template><Card title="Hi {{ who }}"><label text="{{ who }}"/><template slot="footer"><quad/></template></Card></template></component>"""),
            ("Cards/Card.mt", """<component><property type="string" name="title"/><template><frame><label text="{{ title }}"/><slot/><slot name="footer"/></frame></template></component>"""));

        result.Diagnostics.Should().BeEmpty();
        result.Keys.Should().BeEquivalentTo("Main", "Cards.Card");
        result.Render("Main", Data(("who", "Zed"))).Xml.Should().Contain("""<frame><label text="Hi Zed" /><label text="Zed" /><quad /></frame>""");
    }

    [Fact]
    public void Errors_Are_Reported_At_The_Line_And_Column_Of_The_Template()
    {
        var syntax = Compile(("A.mt", "<component>\n  <template>\n    <label if=\"{{ x }}\"/>\n  </template>\n</component>"));
        var expression = Compile(("B.mt", "<component>\n  <template>\n    <label text=\"{{ missing }}\"/>\n  </template>\n</component>"));
        var unknown = Compile(("C.mt", "<component>\n  <template>\n    <Nope/>\n  </template>\n</component>"));

        syntax.Diagnostics.Single().Should().Match<MtDiagnostic>(d => d.Code == "MT0006" && d.Position.Line == 3);
        expression.Diagnostics.Single().Should().Match<MtDiagnostic>(d => d.Code == "CS0103" && d.Position.File == "B.mt" && d.Position.Line == 3 && d.Position.Column == 21);
        unknown.Diagnostics.Single().Code.Should().Be("MT0009");
        expression.Success.Should().BeFalse();
        expression.Invoking(static r => r.Render("B", Data())).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void The_Compiled_Component_Of_One_Compile_Is_Imported_By_Another()
    {
        var library = Compile(("Box.mt", """<component><property type="string" name="text"/><template><label text="{{ text }}"/></template></component>"""));
        var context = new Resolver(library);
        var consumer = TemplateCompiler.Compile([new MtSource("Main.mt", "<component><template><Box text=\"in\"/></template></component>")],
            new CompileOptions([library.Assembly!]), context);

        consumer.Diagnostics.Should().BeEmpty();
        consumer.Render("Main", Data()).Xml.Should().Contain("""<label text="in" />""");
    }

    [Fact]
    public void A_Compiled_Component_With_Generic_And_Numeric_Properties_Is_Used_By_Another_Compile()
    {
        var library = Compile(("Row.mt", """
            <component>
                <property type="int" name="n"/>
                <property type="List&lt;int&gt;" name="values"/>
                <template><label foreach="var v in values" text="{{ v * n }}"/></template>
            </component>
            """));
        var consumer = TemplateCompiler.Compile([new MtSource("Main.mt", "<component><template><Row n=\"{{ 2 }}\" values=\"{{ new List&lt;int&gt; { 1, 3 } }}\"/></template></component>")],
            new CompileOptions([library.Assembly!]), new Resolver(library));

        consumer.Diagnostics.Should().BeEmpty();
        consumer.Render("Main", Data()).Xml.Should().Contain("""<label text="2" /><label text="6" />""");
    }

    [Fact]
    public void An_Unloaded_Context_Takes_The_Templates_With_It()
    {
        var (weakContext, templates, xml) = CompileRenderAndUnload();

        for (var i = 0; i < 10 && weakContext.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        xml.Should().Contain("<label text=\"a\" />");
        weakContext.IsAlive.Should().BeFalse();
        templates.IsLoaded.Should().BeFalse();
        templates.Invoking(static t => t.Render("Main", Data())).Should().Throw<ObjectDisposedException>();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Context, CompiledTemplates Templates, string Xml) CompileRenderAndUnload()
    {
        var context = new AssemblyLoadContext("templates", isCollectible: true);
        var templates = Compile(context, ("Main.mt", """<component><template><label text="a"/></template></component>"""));
        var xml = templates.Render("Main", Data()).Xml;
        context.Unload();
        return (new WeakReference(context), templates, xml);
    }

    [Fact]
    public void A_Template_That_Imports_From_Another_Context_Is_Unloaded_With_Both_And_Can_Be_Loaded_Again()
    {
        var (library, consumer, xml) = CompileTwoAndUnload();

        for (var i = 0; i < 10 && (library.IsAlive || consumer.IsAlive); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        xml.Should().Contain("""<label text="in" />""");
        library.IsAlive.Should().BeFalse();
        consumer.IsAlive.Should().BeFalse();
        CompileTwoAndUnload().Xml.Should().Be(xml);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Library, WeakReference Consumer, string Xml) CompileTwoAndUnload()
    {
        var libraryContext = new AssemblyLoadContext("library", isCollectible: true);
        var library = Compile(libraryContext, ("Box.mt", """<component><property type="string" name="text"/><template><label text="{{ text }}"/></template></component>"""));
        var consumerContext = new Resolver(library);
        var consumer = TemplateCompiler.Compile([new MtSource("Main.mt", "<component><template><Box text=\"in\"/></template></component>")],
            new CompileOptions([library.Assembly!]), consumerContext);
        var xml = consumer.Render("Main", Data()).Xml;
        consumerContext.Unload();
        libraryContext.Unload();
        return (new WeakReference(libraryContext), new WeakReference(consumerContext), xml);
    }

    /// <summary>A context that finds the assembly of another compile.</summary>
    private sealed class Resolver(CompiledTemplates library) : AssemblyLoadContext(isCollectible: true)
    {
        protected override System.Reflection.Assembly? Load(System.Reflection.AssemblyName name) =>
            name.Name == library.Assembly!.GetName().Name ? library.Assembly : null;
    }

    [Fact]
    public void A_Template_With_A_Model_Type_Of_Its_Own_Renders_A_Typed_Model()
    {
        var result = TemplateCompiler.Compile([new MtSource("Main.mt", """<component model="ManiaTemplates.Compiler.Tests.Settings"><template><label text="{{ Title }} {{ Count }}"/></template></component>""")],
            new CompileOptions([typeof(Settings).Assembly]), AssemblyLoadContext.Default);

        result.Diagnostics.Should().BeEmpty(string.Join("\n", result.Diagnostics));
        result.RenderModel("Main", new Settings { Title = "T" }).Xml.Should().Contain("""<label text="T 2" />""");
    }

    [Fact]
    public void A_Registry_Compiles_What_Is_Added_And_Keeps_The_Last_Good_Compile()
    {
        var registry = new TemplateRegistry(new CompileOptions(), AssemblyLoadContext.Default);
        registry.Invoking(static r => r.Render("A", Data())).Should().Throw<InvalidOperationException>();

        registry.Add("A.mt", "<component><template><label text=\"a\"/></template></component>");
        registry.Compile().Success.Should().BeTrue();
        registry.Render("A", Data()).Xml.Should().Contain("text=\"a\"");

        registry.Add("B.mt", "<component><template><Nope/></template></component>");
        registry.Compile().Success.Should().BeFalse();
        registry.Render("A", Data()).Xml.Should().Contain("text=\"a\"");

        registry.Remove("B.mt").Should().BeTrue();
        registry.Add("A.mt", "<component><template><label text=\"changed\"/></template></component>");
        registry.Compile().Success.Should().BeTrue();
        registry.Render("A", Data()).Xml.Should().Contain("text=\"changed\"");
    }
}

public sealed class Settings
{
    public required string Title { get; init; }

    public int Count { get; set; } = 2;
}
