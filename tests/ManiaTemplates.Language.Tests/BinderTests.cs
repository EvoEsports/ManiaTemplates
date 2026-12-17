using FluentAssertions;

namespace ManiaTemplates.Language.Tests;

public class BinderTests
{
    private static MtComponent Parse(string path, string text)
    {
        var result = MtParser.Parse(new MtSource(path, text));
        result.Diagnostics.Should().BeEmpty();
        return result.Component!;
    }

    private static MtComponentSignature Library(string library, string name, params string[] slots) =>
        new(library + "." + name, name, null, new[] { new MtPropertySignature("title", "string", true), new MtPropertySignature("size", "double", false) }, slots);

    private static string[] Bind(string main, MtComponentSignature[]? libraries = null, params (string Path, string Text)[] others) =>
        BindIn("Main.mt", main, libraries, [], others);

    private static string[] BindIn(string path, string main, MtComponentSignature[]? libraries, string[] globalUsings, params (string Path, string Text)[] others)
    {
        var project = others.Select(static o => Parse(o.Path, o.Text)).Prepend(Parse(path, main)).ToList();
        return MtBinder.Bind(project, libraries ?? [], "Demo", globalUsings).Select(static d => d.Code + " " + d.Message + " " + d.Hint).ToArray();
    }

    private static string MainTemplate(string template, string usings = "") => $"<component>{usings}<template>{template}</template></component>";

    private const string Card = "<component><property type=\"string\" name=\"title\"/><property type=\"int\" name=\"n\" default=\"1\"/><template><slot/><slot name=\"footer\"/></template></component>";

    [Fact]
    public void A_Tag_Resolves_In_The_Namespace_Of_The_Template_And_The_Ones_That_Contain_It()
    {
        var project = new[] { Parse("Cards/Main.mt", MainTemplate("<Card title=\"a\"/>")), Parse("Card.mt", Card) };

        MtBinder.Bind(project, [], "Demo").Should().BeEmpty();
        ((MtComponentUse)project[0].Template!.Children.Single()).Target!.FullName.Should().Be("Demo.Card");
    }

    [Fact]
    public void Another_Namespace_Needs_A_Using_Or_The_Qualified_Tag()
    {
        Bind(MainTemplate("<Card title=\"a\"/>"), null, ("Cards/Card.mt", Card)).Should().ContainSingle()
            .Which.Should().StartWith(MtCodes.Unresolved).And.Contain("Demo.Cards");
        Bind(MainTemplate("<Card title=\"a\"/>", "<using namespace=\"Demo.Cards\"/>"), null, ("Cards/Card.mt", Card)).Should().BeEmpty();
        Bind(MainTemplate("<Demo.Cards.Card title=\"a\"/>"), null, ("Cards/Card.mt", Card)).Should().BeEmpty();
    }

    [Fact]
    public void A_Component_Of_A_Library_Is_Found_Through_A_Using_Or_A_Global_Using()
    {
        var window = new[] { Library("EvoSC.Ui.Components", "Window") };

        Bind(MainTemplate("<Window title=\"a\"/>"), window).Should().ContainSingle().Which.Should().StartWith(MtCodes.Unresolved);
        Bind(MainTemplate("<Window title=\"a\"/>", "<using namespace=\"EvoSC.Ui.Components\"/>"), window).Should().BeEmpty();
        BindIn("Main.mt", MainTemplate("<Window title=\"a\"/>"), window, ["EvoSC.Ui.Components"]).Should().BeEmpty();
    }

    [Fact]
    public void A_Name_Two_Usings_Bring_Is_Ambiguous_Unless_Qualified_And_The_Own_Namespace_Comes_First()
    {
        var libraries = new[] { Library("A", "Window"), Library("B", "Window") };
        const string usings = "<using namespace=\"A\"/><using namespace=\"B\"/>";
        const string own = "<component><property type=\"string\" name=\"title\"/><template><frame/></template></component>";

        Bind(MainTemplate("<Window title=\"x\"/>", usings), libraries).Should().ContainSingle().Which.Should().StartWith(MtCodes.Ambiguous);
        Bind(MainTemplate("<A.Window title=\"x\"/>", usings), libraries).Should().BeEmpty();
        Bind(MainTemplate("<Window title=\"x\"/>", usings), libraries, ("Window.mt", own)).Should().BeEmpty();
    }

    [Fact]
    public void Two_Templates_That_Make_The_Same_Class_Are_Reported()
    {
        Bind(MainTemplate("<frame/>"), null, ("A/Card.mt", Card), ("a/Card.mt", Card)).Should().HaveCount(2)
            .And.AllSatisfy(static d => d.Should().StartWith(MtCodes.Duplicate));
    }

    [Theory]
    [InlineData("<Missing/>", MtCodes.Unresolved)]
    [InlineData("<Card/>", MtCodes.MissingProperty)]
    [InlineData("<Card title=\"a\" tilte=\"b\"/>", MtCodes.UnknownProperty)]
    [InlineData("<Card title=\"a\"><template slot=\"fooer\"/></Card>", MtCodes.UnknownSlot)]
    public void A_Use_That_Does_Not_Fit_Is_Reported(string template, string code)
    {
        Bind(MainTemplate(template), null, ("Card.mt", Card)).Should().ContainSingle().Which.Should().StartWith(code);
    }

    [Fact]
    public void Content_For_A_Component_Without_A_Default_Slot_Is_Reported()
    {
        const string footerOnly = "<component><template><slot name=\"footer\"/></template></component>";

        Bind(MainTemplate("<Box><label/></Box>"), null, ("Box.mt", footerOnly)).Should().ContainSingle().Which.Should().StartWith(MtCodes.UnknownSlot);
        Bind(MainTemplate("<Box><template slot=\"footer\"><label/></template></Box>"), null, ("Box.mt", footerOnly)).Should().BeEmpty();
    }

    [Fact]
    public void A_Component_May_Use_Itself_And_Fillers_See_The_Slots_Of_Their_Own_Template()
    {
        const string tree = "<component><property type=\"int\" name=\"d\"/><template><frame><Tree d=\"1\" if=\"d &lt; 3\"/></frame></template></component>";

        Bind(MainTemplate("<Tree d=\"0\"/>"), null, ("Tree.mt", tree)).Should().BeEmpty();
    }

    [Fact]
    public void A_Component_With_An_Own_Model_Is_Checked_Against_The_Members_Of_The_Type()
    {
        const string own = "<component model=\"My.Model\"><template><frame/></template></component>";
        var model = new OwnModel("global::My.Model", [new MtPropertySignature("x", "int", true), new MtPropertySignature("y", "int", false)]);
        string[] Bind(string template, Func<MtComponent, OwnModel?> resolve) =>
            MtBinder.Bind([Parse("Main.mt", MainTemplate(template)), Parse("Own.mt", own)], [], "Demo", resolveModel: resolve).Select(static d => d.Code).ToArray();

        Bind("<Own x=\"1\" y=\"2\"/>", _ => model).Should().BeEmpty();
        Bind("<Own y=\"2\"/>", _ => model).Should().Equal(MtCodes.MissingProperty);
        Bind("<Own x=\"1\" z=\"2\"/>", _ => model).Should().Equal(MtCodes.UnknownProperty);
        Bind("<Own x=\"1\"/>", _ => null).Should().Equal(MtCodes.Model);
    }
}
