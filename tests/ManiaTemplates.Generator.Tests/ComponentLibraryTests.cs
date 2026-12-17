using System.Reflection;
using FluentAssertions;
using Microsoft.CodeAnalysis;

namespace ManiaTemplates.Generator.Tests;

public class ComponentLibraryTests
{
    private static readonly (string, string) Window = ("Window.mt", """
        <component>
            <property type="string" name="title"/>
            <property type="double" name="width" default="10"/>
            <template>
                <frame size="{{ width }} 5"><label text="{{ title }}"/><slot/><frame><slot name="footer"/></frame></frame>
            </template>
        </component>
        """);

    private static MetadataReference Lib() => Harness.Library("Lib", Window, ("Card.mt", "<component><template><quad/></template></component>"));

    private const string Driver = "public static class Driver { public static string Run() => MainTemplate.Render(new MainModel()).Xml; }";

    private static Harness.Outcome Consume(string template, MetadataReference[]? references = null, params (string Path, string Text)[] others) =>
        ConsumeWith("<using namespace=\"Lib\"/>", template, references, others);

    private static Harness.Outcome ConsumeWith(string usings, string template, MetadataReference[]? references = null, params (string Path, string Text)[] others) =>
        Harness.Run(Driver, new Harness.Settings("App", false, references ?? [Lib()]), [("Main.mt", $"<component>{usings}<template>{template}</template></component>"), .. others]);

    [Fact]
    public void A_Component_Of_A_Referenced_Library_Is_Used_By_Its_Name_With_A_Using()
    {
        var outcome = Consume("""<Window title="T" width="{{ 2.5 }}"><label text="in"/><template slot="footer"><quad/></template></Window><Card/>""");

        outcome.Diagnostics.Should().BeEmpty(string.Join("\n", outcome.Diagnostics));
        outcome.Xml.Should().Be("""<manialink version="3" name="Main"><frame size="2.5 5"><label text="T" /><label text="in" /><frame><quad /></frame></frame><quad /></manialink>""");
    }

    [Theory]
    [InlineData("""<Window/>""", "MT0012")]
    [InlineData("""<Window title="a" colour="b"/>""", "MT0011")]
    [InlineData("""<Window title="a"><template slot="header"/></Window>""", "MT0013")]
    [InlineData("""<Nope/>""", "MT0009")]
    [InlineData("""<Card><label/></Card>""", "MT0013")]
    public void A_Use_That_Does_Not_Fit_The_Library_Is_Reported(string template, string code)
    {
        var outcome = Consume(template);

        outcome.Diagnostics.Select(static d => d.Id).Should().Contain(code);
    }

    [Fact]
    public void A_Value_Of_The_Wrong_Type_Is_Reported_By_The_Compiler_At_The_Template()
    {
        var outcome = Consume("""<Window title="a" width="{{ &quot;wide&quot; }}"/>""");

        var diagnostic = outcome.Diagnostics.Single(static d => d.Id == "CS0029");
        diagnostic.Location.GetMappedLineSpan().Path.Should().Be("/project/Main.mt");
    }

    [Fact]
    public void A_Component_Of_A_Library_Is_Found_Through_A_Global_Using_Or_Its_Qualified_Tag()
    {
        ConsumeWith("", """<Window title="a"/>""").Diagnostics.Should().Contain(static d => d.Id == "MT0009"
            && d.GetMessage(null).Contains("<using namespace=\"Lib\"/>") && d.Descriptor.Title.ToString() == "A component is not found");
        ConsumeWith("", """<Lib.Window title="a"/>""").Diagnostics.Should().BeEmpty();
        var global = Harness.Run(Driver, new Harness.Settings("App", false, [Lib()], GlobalUsings: ["Lib"]),
            ("Main.mt", """<component><template><Window title="a"/></template></component>"""));
        global.Diagnostics.Should().BeEmpty(string.Join("\n", global.Diagnostics));
    }

    [Fact]
    public void Two_Libraries_With_The_Same_Name_Are_Ambiguous_Until_One_Is_Qualified()
    {
        MetadataReference[] both = [Lib(), Harness.Library("Other", Window)];
        const string usings = "<using namespace=\"Lib\"/><using namespace=\"Other\"/>";

        ConsumeWith(usings, """<Window title="a"/>""", both).Diagnostics.Select(static d => d.Id).Should().Contain("MT0010");
        var qualified = ConsumeWith(usings, """<Other.Window title="a"/>""", both);
        qualified.Diagnostics.Should().BeEmpty(string.Join("\n", qualified.Diagnostics));
    }

    [Fact]
    public void Two_Templates_That_Make_The_Same_Class_Are_Reported_Instead_Of_Breaking_The_Generator()
    {
        var outcome = ConsumeWith("", "<frame/>", [], ("A/Card.mt", "<component><template><quad/></template></component>"),
            ("a/Card.mt", "<component><template><label/></template></component>"));

        outcome.Diagnostics.Select(static d => d.Id).Should().Equal("MT0018", "MT0018");
    }

    [Fact]
    public void A_Template_Of_A_Plugin_Is_Internal_And_Cannot_Be_Used_By_Another_Assembly()
    {
        var @internal = Harness.Run("public static class LibraryDriver { public static string Run() => \"\"; }", new Harness.Settings("Plugin", false), Window);
        var consumer = Consume("""<Window title="a"/>""", [MetadataReference.CreateFromImage(@internal.Image!)]);

        consumer.Diagnostics.Select(static d => d.Id).Should().Contain("MT0009");
    }

    [Fact]
    public void A_Component_Holds_No_State()
    {
        var outcome = Harness.Run("public static class Driver { public static string Run() => \"\"; }", new Harness.Settings("Lib", true), Window, ("Card.mt", "<component><template><quad/></template></component>"));
        var assembly = Assembly.Load(outcome.Image!);

        var fields = assembly.GetTypes().Where(static t => t.Name.EndsWith("Template")).SelectMany(static t => t.GetFields(BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic));
        fields.Should().BeEmpty();
    }
}
